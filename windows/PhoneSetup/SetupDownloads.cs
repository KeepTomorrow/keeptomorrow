using System.IO.Compression;
using System.Security.Cryptography;

namespace KeepTomorrow.PhoneSetup;

internal static class SetupDownloads
{
    // Pin each release. Check Google's repository XML and the APK signing certificate when updating.
    private const string ToolsUrl = "https://dl.google.com/android/repository/platform-tools_r37.0.3-win.zip";
    private const string ToolsHash = "89d108360a3bf2924d3bea837239edaccc22fd6ff5befd3787c4348a9fe4f09d";
    private const string AppUrl = "https://keeptomorrow.app/app/v1/KeepTomorrow-7.apk";
    internal const string AppHash = "b7b028d371970114e662a1b0e556948a92267c0594da3bd07c42ed494441bced";
    internal const string PreviousAppHash = "f0a30e0be756b3617a2b2cb52e32419ffe4ef03d401cfda63ae61fa7487867d0";
    private static readonly string Cache = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeepTomorrow", "PhoneSetup");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };

    // An existing owner can reopen the previous signed beta while its normal update is pending.
    internal static bool MatchesInstalledApp(string digest, string expected, bool alreadyOwner) =>
        digest.StartsWith(expected + " ", StringComparison.OrdinalIgnoreCase) ||
        (alreadyOwner && digest.StartsWith(PreviousAppHash + " ", StringComparison.OrdinalIgnoreCase));

    public static async Task<string> PrepareToolsAsync(IProgress<string> progress, CancellationToken ct)
    {
        progress.Report("Checking Google’s Android connection tools…");
        var zip = await DownloadAsync(ToolsUrl, ToolsHash, 8_188_601, ct);
        var directory = Directory.CreateDirectory(Path.Combine(Cache, "platform-tools-37.0.3")).FullName;
        using var archive = ZipFile.OpenRead(zip);
        foreach (var name in new[] { "adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll", "NOTICE.txt" })
        {
            var entry = archive.GetEntry("platform-tools/" + name) ?? throw new InvalidDataException("The Android tools are incomplete.");
            await using var expected = entry.Open();
            var hash = await SHA256.HashDataAsync(expected, ct);
            var path = Path.Combine(directory, name);
            if (await MatchesAsync(path, hash, entry.Length, ct)) continue;
            await using var source = entry.Open();
            await SaveAsync(source, path, hash, entry.Length, ct);
        }
        return Path.Combine(directory, "adb.exe");
    }

    public static Task<string> DownloadAppAsync(IProgress<string> progress, CancellationToken ct)
    {
        progress.Report("Checking the KeepTomorrow Android download…");
        return DownloadAsync(AppUrl, AppHash, 10_958_183, ct);
    }

    private static async Task<string> DownloadAsync(string url, string digest, long size, CancellationToken ct)
    {
        Directory.CreateDirectory(Cache);
        var path = Path.Combine(Cache, Path.GetFileName(new Uri(url).AbsolutePath));
        var hash = Convert.FromHexString(digest);
        if (await MatchesAsync(path, hash, size, ct)) return path;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(deadline.Token);
        await SaveAsync(source, path, hash, size, deadline.Token);
        return path;
    }

    private static async Task<bool> MatchesAsync(string path, byte[] hash, long size, CancellationToken ct)
    {
        if (!File.Exists(path)) return false;
        await using var file = File.OpenRead(path);
        if (file.Length != size) return false;
        var actual = await SHA256.HashDataAsync(file, ct);
        return hash.SequenceEqual(actual);
    }

    internal static async Task SaveAsync(Stream source, string path, byte[] hash, long size, CancellationToken ct)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var buffer = new byte[81920];
            await using (var file = File.Create(temp))
            {
                int count;
                while ((count = await source.ReadAsync(buffer, ct)) > 0)
                {
                    if (file.Position + count > size) throw Damaged();
                    await file.WriteAsync(buffer.AsMemory(0, count), ct);
                }
            }
            if (!await MatchesAsync(temp, hash, size, ct)) throw Damaged();
            try { File.Move(temp, path, overwrite: true); }
            catch (IOException)
            {
                // Another window may already be using the same verified file.
                if (!await MatchesAsync(path, hash, size, ct)) throw;
            }
        }
        finally { File.Delete(temp); }
    }

    private static InvalidDataException Damaged() =>
        new("The download did not match the official release. Check your connection and try again.");
}
