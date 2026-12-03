using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace KeepTomorrow.Service;

/// <summary>
/// Keeps this PC on our newest version, also while it's locked and the user can't run setup. Once a day it reads
/// our server's manifest for Windows, signed with our update key (scripts/publish-windows.ps1), and runs a newer
/// setup silently. Setup stops this service, puts the old version back if anything fails, and starts the new one.
/// </summary>
/// <param name="folder">Where setups go, in the service's folder, which only SYSTEM and administrators can open.</param>
/// <param name="run">Starts a setup.</param>
internal sealed partial class AppUpdates(HttpClient http, string folder, Version current, byte[] publicKey, Action<string> run, ILogger<AppUpdates> log)
    : DailyJob(log)
{
    private const string Header = "keeptomorrow-windows 1";
    private const long MaxSize = 512L << 20;

    /// <summary>
    /// The public half of our update key. The private half never leaves our computers. Debug builds trust the sandbox
    /// test's key instead, which anyone may know (scripts/publish-windows.ps1 -Test), and only talk to a server on this PC.
    /// </summary>
#if DEBUG
    private static readonly byte[] UpdateKey = Convert.FromHexString("2c70c7ae82286c46c4a02c1849ee2675697339cf98e5d506c7138428e2a049aa");
#else
    private static readonly byte[] UpdateKey = Convert.FromHexString("86716aee98eb41bdec04a63b0460e2cae06f9e84a5f10b45fe481f8f9cc8fc77");
#endif

    public AppUpdates(HttpClient http, LockStore store, ILogger<AppUpdates> log)
        : this(http, Path.Combine(store.Folder, "update"), Running(), UpdateKey, Start, log)
    {
    }

    public sealed record Update(Version Version, string File, long Size, string Sha256);

    protected override Task WorkAsync(CancellationToken stop) => CheckAsync(stop);

    /// <summary>Starts the setup of a newer version and returns its path, or null if there's none to start.</summary>
    internal async Task<string?> CheckAsync(CancellationToken stop)
    {
        var text = await Download.BytesAsync(http, "/windows/v1/manifest", 1 << 12, stop);
        var signature = await Download.BytesAsync(http, "/windows/v1/manifest.sig", 64, stop);
        if (!Lists.Verify(text, signature, publicKey)) throw new InvalidDataException("Bad signature");
        var update = Parse(text) ?? throw new InvalidDataException("Bad manifest");
        if (update.Version <= current)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); // The setup that brought this version.
            return null;
        }
        // A failed setup puts the old version back, which would try again right away. So once a day.
        var setup = Path.Combine(folder, update.File);
        if (File.Exists(setup) && File.GetLastWriteTimeUtc(setup) > DateTime.UtcNow.AddDays(-1)) return null;
        Directory.CreateDirectory(folder);
        await Download.FileAsync(http, $"/windows/v1/{update.File}", setup + ".part", update.Size, update.Sha256, stop);
        File.Move(setup + ".part", setup, overwrite: true); // Only a setup that checks out counts as tried.
        log.LogInformation("Installing {Version}", update.Version);
        run(setup);
        return setup;
    }

    /// <summary>
    /// Reads a manifest: a header, then <c>version</c>, <c>file</c>, <c>size</c> and <c>sha256</c>, one per line.
    /// Null if anything is off. The file's name follows from the version, so it can't point anywhere else.
    /// </summary>
    internal static Update? Parse(byte[] text)
    {
        var lines = Encoding.UTF8.GetString(text).Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).ToArray();
        string? Value(int line, string key) => lines[line].StartsWith(key + " ", StringComparison.Ordinal) ? lines[line][(key.Length + 1)..] : null;
        return lines.Length == 5 && lines[0] == Header
            && Version.TryParse(Value(1, "version"), out var version) && version.Build >= 0 && version.Revision < 0
            && Value(2, "file") is { } file && file == $"KeepTomorrow-{version}-setup.exe"
            && long.TryParse(Value(3, "size"), NumberStyles.None, CultureInfo.InvariantCulture, out var size) && size is > 0 and <= MaxSize
            && Value(4, "sha256") is { } sha256 && Sha256Pattern().IsMatch(sha256)
            ? new(version, file, size, sha256)
            : null;
    }

    /// <summary>This build's version, as major.minor.patch like in the manifest.</summary>
    private static Version Running()
    {
        var version = typeof(AppUpdates).Assembly.GetName().Version!;
        return new(version.Major, version.Minor, version.Build);
    }

    /// <summary>Runs a setup silently. It stops this service at once, so nothing waits for it.</summary>
    private static void Start(string setup) =>
        Process.Start(new ProcessStartInfo(setup, $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=\"{setup}.log\"") { UseShellExecute = false })?.Dispose();

    [GeneratedRegex(@"^[0-9a-f]{64}\z")]
    private static partial Regex Sha256Pattern();
}
