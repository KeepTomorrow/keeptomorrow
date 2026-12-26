using System.Net;
using KeepTomorrow.Filter;
using KeepTomorrow.Lock;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KeepTomorrow.Service;

/// <summary>Runs the DNS filter on this PC's loopback addresses and keeps Windows pointed at it.</summary>
internal sealed class FilterService(WindowsLock windowsLock, Lists lists, SafetyNet safetyNet, ILogger<FilterService> log) : BackgroundService
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var upstream = new Upstream();
        using var v4 = new DnsServer(new IPEndPoint(IPAddress.Loopback, 53), Blocklist.Parse([]), upstream.Servers);
        using var v6 = new DnsServer(new IPEndPoint(IPAddress.IPv6Loopback, 53), Blocklist.Parse([]), upstream.Servers);
        // The lists go in before the servers answer, and again whenever categories, custom domains or lists change.
        IReadOnlyList<Category> categories = [];
        IReadOnlyList<string> customDomains = [];
        var loaded = false;
        var reloading = new object();
        void Reload(IReadOnlyList<Category>? changedCategories = null, IReadOnlyList<string>? changedCustom = null)
        {
            lock (reloading) // One at a time, so an older load can't end up in use.
            {
                categories = changedCategories ?? categories;
                customDomains = changedCustom ?? customDomains;
                try
                {
                    var blocklist = lists.Load(categories, customDomains);
                    v4.Blocklist = v6.Blocklist = blocklist;
                    DnsRedirect.FlushCache(); // Names Windows already looked up follow the new lists right away.
                    loaded = true;
                    log.LogInformation("Loaded {Count} blocked domains, extra categories: {Categories}, custom: {Custom}",
                        blocklist.Count, string.Join(", ", categories), customDomains.Count);
                }
                catch (Exception e) when (loaded) // The first load has to work. Later, the lists in use stay.
                {
                    log.LogError(e, "Couldn't reload the lists");
                }
            }
        }
        windowsLock.WatchFilter((cats, domains) => Reload(cats, domains));
        lists.Updated += () => Reload();
        var serving = Task.WhenAll(v4.RunAsync(stop), v6.RunAsync(stop));

        // Only point Windows at the filter once it answers. The settings stay when the service
        // stops, so names don't resolve at all rather than unfiltered; uninstalling removes them.
        using var timer = new PeriodicTimer(CheckEvery);
        try
        {
            Protection.Ensure(log, windowsLock.EffectiveLevel());
            windowsLock.LevelChanged += level => Protection.Ensure(log, level);
            while (await timer.WaitForNextTickAsync(stop))
            {
                Beat(); // Not at start, so a service that keeps crashing never looks alive.
                Protection.Ensure(log, windowsLock.EffectiveLevel());
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
        await serving;
    }

    private void Beat()
    {
        try
        {
            safetyNet.Beat();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogError(e, "Couldn't tell the safety net that the service runs");
        }
    }
}
