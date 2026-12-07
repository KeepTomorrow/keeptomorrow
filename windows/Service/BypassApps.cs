using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using KeepTomorrow.Lock;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KeepTomorrow.Service;

/// <summary>
/// While the PC is locked, closes apps that tunnel around the filter and ignore browser policies: Tor Browser,
/// Psiphon, and browsers with a built-in VPN. They're known by file name or, if renamed, by who signed them.
/// </summary>
internal sealed class BypassApps(WindowsLock windowsLock, ILogger<BypassApps> log) : BackgroundService
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(2);
    private static readonly string[] Names =
    [
        "tor", "psiphon3", "opera", "aloha",
#if DEBUG
        "kt-bypass-test", // For the sandbox test.
#endif
    ];
    private static readonly string[] Publishers = ["The Tor Project", "Psiphon Inc", "Opera Norway AS", "Aloha Mobile"];

    private readonly Dictionary<int, string> seen = []; // Process id to name, so each process is looked at once.

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(CheckEvery);
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                try
                {
                    if (IsLocked()) CloseAll();
                    else seen.Clear();
                }
                catch (Exception e) // Never stops the service, which also runs the filter.
                {
                    log.LogError(e, "Couldn't look for bypass apps");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }

    private bool IsLocked()
    {
        try
        {
            return windowsLock.State() is { } state && Levels.BlocksBypasses(state.Level);
        }
        catch (JsonException)
        {
            return true; // A damaged lock file keeps everything on, as in WindowsLock.
        }
    }

    private void CloseAll()
    {
        var running = Process.GetProcesses();
        foreach (var gone in seen.Keys.Except(running.Select(process => process.Id)).ToList()) seen.Remove(gone);
        foreach (var process in running)
        {
            using (process)
            {
                if (seen.TryGetValue(process.Id, out var name) && name == process.ProcessName) continue;
                seen[process.Id] = process.ProcessName;
                if (!IsBypass(process)) continue;
                try
                {
                    process.Kill();
                    log.LogInformation("Closed {Name}, which gets around the filter", process.ProcessName);
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                {
                    log.LogWarning(e, "Couldn't close {Name}", process.ProcessName);
                }
            }
        }
    }

    private static bool IsBypass(Process process)
    {
        if (Names.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase)) return true;
        try
        {
            return process.MainModule?.FileName is { } file && Publisher(file) is { } publisher && Publishers.Any(publisher.Contains);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return false; // A protected process, or gone already.
        }
    }

    /// <summary>The subject of the file's signing certificate, or null if it isn't signed.</summary>
    private static string? Publisher(string file)
    {
        try
        {
#pragma warning disable SYSLIB0057 // Its replacement, X509CertificateLoader, can't read a signed file.
            using var certificate = X509Certificate.CreateFromSignedFile(file);
#pragma warning restore SYSLIB0057
            return certificate.Subject;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
