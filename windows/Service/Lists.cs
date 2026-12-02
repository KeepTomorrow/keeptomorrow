using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using KeepTomorrow.Filter;
using KeepTomorrow.Lock;
using Microsoft.Extensions.Logging;
using Org.BouncyCastle.Math.EC.Rfc8032;

namespace KeepTomorrow.Service;

/// <summary>
/// The blocklists: the ones the service came with, or newer ones from our server, like on Android. The server
/// publishes a manifest with the SHA-256 of every list file, signed with our list key (scripts/publish-lists.sh).
/// A downloaded set is checked when it arrives and again whenever it's used, and whichever set is newer wins.
/// Both sets have a <c>blocklist</c> folder (always on) and a <c>categories</c> folder.
/// </summary>
/// <param name="bundled">The lists the service came with.</param>
/// <param name="folder">The service's own folder, which only SYSTEM and administrators can open.</param>
internal sealed partial class Lists(string bundled, string folder, HttpClient http, byte[] publicKey)
{
    private const string Header = "keeptomorrow-lists 1";
    private const long MaxFile = 64L << 20;
    private static readonly TimeSpan MaxDownload = TimeSpan.FromMinutes(10);

    /// <summary>The public half of the list signing key, the same as in the Android app. The private half never leaves our computers.</summary>
    private static readonly byte[] ListKey = Convert.FromHexString("2656e96cd0c784db0fca372f0974897db17fda21cc07de0b15626b339690bcf2");

    private readonly object swapping = new();
    private readonly SemaphoreSlim updating = new(1, 1);

    public Lists(string folder, HttpClient http) : this(Path.Combine(AppContext.BaseDirectory, "lists"), folder, http, ListKey)
    {
    }

    public sealed record Entry(string Sha256, long Size, string Path);

    public sealed record Manifest(long Version, IReadOnlyList<Entry> Entries);

    /// <summary>Raised after newer lists were swapped in.</summary>
    public event Action? Updated;

    private string Downloaded => Path.Combine(folder, "lists");

    /// <summary>
    /// The always-on lists and the given categories, from the newer set. A category the download lacks comes from
    /// the bundled set, and one that isn't <see cref="Available"/> adds nothing.
    /// </summary>
    public Blocklist Load(IEnumerable<Category> categories)
    {
        lock (swapping) // Not while an update swaps the files.
        {
            var set = Installed(Downloaded) is { } download && download.Version > BundledVersion() ? Downloaded : bundled;
            var files = Blocklist.FilesIn(Path.Combine(set, "blocklist")).ToList();
            foreach (var name in categories.Intersect(Available()).Select(Name))
            {
                var found = CategoryFiles(set, name);
                files.AddRange(found.Count > 0 ? found : CategoryFiles(bundled, name));
            }
            return Blocklist.FromFiles(files);
        }
    }

    /// <summary>
    /// The categories whose list came with the service, the only ones the app offers. Builds from the public repo
    /// have none, because our lists are private, and like on Android a download doesn't add any.
    /// </summary>
    public Category[] Available() => [.. Enum.GetValues<Category>().Where(category => CategoryFiles(bundled, Name(category)).Count > 0)];

    /// <summary>Fetches and installs newer lists. True if the lists changed.</summary>
    public async Task<bool> UpdateAsync(CancellationToken stop)
    {
        await updating.WaitAsync(stop); // One at a time: they share lists.new.
        try
        {
            var text = await DownloadAsync("/lists/v1/manifest", 1 << 16, stop);
            var signature = await DownloadAsync("/lists/v1/manifest.sig", 64, stop);
            if (!Verify(text, signature, publicKey)) throw new InvalidDataException("Bad signature");
            var manifest = Parse(text) ?? throw new InvalidDataException("Bad manifest");
            var installed = Installed(Downloaded);
            if (manifest.Version <= Math.Max(installed?.Version ?? 0, BundledVersion())) return false;

            var next = Path.Combine(folder, "lists.new");
            if (Directory.Exists(next)) Directory.Delete(next, recursive: true);
            foreach (var entry in manifest.Entries)
            {
                var target = Path.Combine(next, entry.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                // Unchanged files are copied from the current set, or downloaded if the copy doesn't match.
                if (installed?.Entries.Contains(entry) == true && await TryCopyAsync(Path.Combine(Downloaded, entry.Path), entry, target, stop)) continue;
                await GetAsync($"/lists/v1/{entry.Sha256}", (input, token) => SaveAsync(input, entry, target, token), stop);
            }
            LockStore.Replace(Path.Combine(next, "manifest.sig"), signature);
            LockStore.Replace(Path.Combine(next, "manifest"), text); // Written last: a folder without it is never used.
            lock (swapping)
            {
                if (Directory.Exists(Downloaded)) Directory.Delete(Downloaded, recursive: true); // If this is cut short, Installed() rejects what's left.
                Directory.Move(next, Downloaded);
            }
            Updated?.Invoke();
            return true;
        }
        finally
        {
            updating.Release();
        }
    }

    internal static bool Verify(byte[] message, byte[] signature, byte[] key) =>
        signature.Length == Ed25519.SignatureSize && Ed25519.Verify(signature, 0, key, 0, message, 0, message.Length);

    /// <summary>Reads a manifest: a header, <c>version &lt;n&gt;</c>, then <c>&lt;sha256&gt; &lt;size&gt; &lt;path&gt;</c> per file. Null if anything is off.</summary>
    internal static Manifest? Parse(byte[] text)
    {
        var lines = Encoding.UTF8.GetString(text).Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => line.Trim().Length > 0).ToArray();
        if (lines.Length < 3 || lines[0] != Header || !lines[1].StartsWith("version ", StringComparison.Ordinal) || !TryParse(lines[1][8..], out var version))
        {
            return null;
        }
        List<Entry> entries = [];
        foreach (var line in lines[2..])
        {
            var parts = line.Split(' ');
            if (parts.Length != 3 || !Sha256Pattern().IsMatch(parts[0]) || !TryParse(parts[1], out var size) || size is < 1 or > MaxFile
                || !PathPattern().IsMatch(parts[2]))
            {
                return null;
            }
            entries.Add(new(parts[0], size, parts[2]));
        }
        return entries.DistinctBy(entry => entry.Path).Count() == entries.Count ? new(version, entries) : null;
    }

    /// <summary>The manifest of the set in <paramref name="dir"/>, or null if the set is missing, incomplete or doesn't check out.</summary>
    internal Manifest? Installed(string dir)
    {
        try
        {
            var text = File.ReadAllBytes(Path.Combine(dir, "manifest"));
            if (!Verify(text, File.ReadAllBytes(Path.Combine(dir, "manifest.sig")), publicKey)) return null;
            var manifest = Parse(text);
            return manifest?.Entries.All(entry => Matches(Path.Combine(dir, entry.Path), entry)) == true ? manifest : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The version of the bundled lists, written by scripts/update-lists.sh.</summary>
    private long BundledVersion()
    {
        try
        {
            return TryParse(File.ReadAllText(Path.Combine(bundled, "lists.version")).Trim(), out var version) ? version : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private static string Name(Category category) => category.ToString().ToLowerInvariant();

    private static List<string> CategoryFiles(string set, string name)
    {
        var dir = Path.Combine(set, "categories");
        return Directory.Exists(dir) ? [.. Blocklist.FilesIn(dir).Where(path => Path.GetFileNameWithoutExtension(path) == name)] : [];
    }

    private static bool Matches(string path, Entry entry)
    {
        using var file = File.OpenRead(path);
        return file.Length == entry.Size && Convert.ToHexStringLower(SHA256.HashData(file)) == entry.Sha256;
    }

    private async Task<byte[]> DownloadAsync(string path, int limit, CancellationToken stop)
    {
        using var bytes = new MemoryStream();
        await GetAsync(path, (input, token) => CopyAsync(input, bytes, limit, token), stop);
        return bytes.ToArray();
    }

    /// <summary>Hands the body of <paramref name="path"/> on our server to <paramref name="read"/>. A stalled download ends after 10 minutes.</summary>
    private async Task GetAsync(string path, Func<Stream, CancellationToken, Task> read, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(MaxDownload);
        using var response = await http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException($"HTTP {(int)response.StatusCode}: {path}");
        await read(await response.Content.ReadAsStreamAsync(timeout.Token), timeout.Token);
    }

    private static async Task<bool> TryCopyAsync(string source, Entry entry, string target, CancellationToken stop)
    {
        try
        {
            await using var input = File.OpenRead(source);
            await SaveAsync(input, entry, target, stop);
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Writes <paramref name="input"/> to <paramref name="target"/> and checks its size and SHA-256. Flushed, so a power cut right after can't leave an empty file.</summary>
    private static async Task SaveAsync(Stream input, Entry entry, string target, CancellationToken stop)
    {
        string sha256;
        await using (var output = new FileStream(target, FileMode.Create, FileAccess.Write))
        {
            sha256 = await CopyAsync(input, output, entry.Size, stop);
            output.Flush(flushToDisk: true);
        }
        if (new FileInfo(target).Length != entry.Size || sha256 != entry.Sha256) throw new InvalidDataException($"Corrupt: {entry.Path}");
    }

    /// <summary>Copies at most <paramref name="limit"/> bytes and returns their SHA-256.</summary>
    private static async Task<string> CopyAsync(Stream input, Stream output, long limit, CancellationToken stop)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 16];
        long size = 0;
        int n;
        while ((n = await input.ReadAsync(buffer, stop)) > 0)
        {
            if ((size += n) > limit) throw new InvalidDataException("Too large");
            hash.AppendData(buffer, 0, n);
            await output.WriteAsync(buffer.AsMemory(0, n), stop);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static bool TryParse(string text, out long value) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    [GeneratedRegex(@"^[0-9a-f]{64}\z")]
    private static partial Regex Sha256Pattern();

    [GeneratedRegex(@"^(blocklist|categories)/[a-z0-9-]+\.(txt|hashes)\z")]
    private static partial Regex PathPattern();
}

/// <summary>Looks for newer lists once a day. The filter reloads when they change.</summary>
internal sealed class ListUpdateJob(Lists lists, ILogger<ListUpdateJob> log) : DailyJob(log)
{
    protected override Task WorkAsync(CancellationToken stop) => lists.UpdateAsync(stop);
}
