using System.IO.Compression;
using System.Security.Cryptography;
using KeepTomorrow.App;

namespace KeepTomorrow.PhoneSetup;

internal static class SetupDownloads
{
    // Pin each release. Check Google's repository XML and the APK signing certificate when updating.
    private const string ToolsUrl = "https://dl.google.com/android/repository/platform-tools_r37.0.3-win.zip";
    private const string ToolsHash = "89d108360a3bf2924d3bea837239edaccc22fd6ff5befd3787c4348a9fe4f09d";
    private const string AppUrl = "https://keeptomorrow.app/app/v1/KeepTomorrow-12.apk";
    internal const string AppHash = "53a461ace1182b11d3f9c55f1cdfb8cea6a7ddbd522f144eb04a955e0bd7b183";
    internal static readonly string[] PreviousAppHashes =
    [
        "0af851ada9cba18bed312f6a48620ee454784139a4c3356e3335124777f6bc85", // 1.0.0-beta.10 (v11)
        "02f6c2be70cc29f4e7f406230501717e5bffe5a940bc4c74dec4152e9bdeda74", // 1.0.0-beta.9 (v10)
        "30592cce444034983ab871764d0d56ede5a747696c6c8f58679d9bb4f486410a", // 1.0.0-beta.8 (v9)
        "173d44ac37108c2115edac282ea1f79577719cbcb7d9b9a99612304125a7b517", // 1.0.0-beta.7 (v8)
        "b7b028d371970114e662a1b0e556948a92267c0594da3bd07c42ed494441bced", // 1.0.0-beta.6 (v7)
    ];
    private static readonly string Cache = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeepTomorrow", "PhoneSetup");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };

    // An existing owner can reopen a recent signed beta while its normal update is pending.
    internal static bool MatchesInstalledApp(string digest, string expected, bool alreadyOwner) =>
        digest.StartsWith(expected + " ", StringComparison.OrdinalIgnoreCase) ||
        (alreadyOwner && PreviousAppHashes.Any(hash => digest.StartsWith(hash + " ", StringComparison.OrdinalIgnoreCase)));

    public static async Task<string> PrepareToolsAsync(IProgress<string> progress, CancellationToken ct)
    {
        progress.Report(Strings.Get("download.checking_tools"));
        var zip = await DownloadAsync(ToolsUrl, ToolsHash, 8_188_601, ct);
        var directory = Directory.CreateDirectory(Path.Combine(Cache, "platform-tools-37.0.3")).FullName;
        using var archive = ZipFile.OpenRead(zip);
        foreach (var name in new[] { "adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll", "NOTICE.txt" })
        {
            var entry = archive.GetEntry("platform-tools/" + name) ?? throw new InvalidDataException(Strings.Get("download.tools_incomplete"));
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
        progress.Report(Strings.Get("download.checking_app"));
        return DownloadAsync(AppUrl, AppHash, 11_659_795, ct);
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
        new(Strings.Get("download.damaged"));
}
