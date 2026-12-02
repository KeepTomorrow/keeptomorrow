using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KeepTomorrow.Service;

/// <summary>
/// Runs <see cref="WorkAsync"/> when the service starts, then once a day, and soon after <see cref="Soon"/>.
/// After a failure it tries again after growing pauses. It goes by the clock, so a PC that was asleep
/// catches up when it wakes.
/// </summary>
internal abstract class DailyJob(ILogger log) : BackgroundService
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);
    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim soon = new(0, 1);

    protected abstract Task WorkAsync(CancellationToken stop);

    public void Soon()
    {
        try
        {
            soon.Release();
        }
        catch (SemaphoreFullException)
        {
            // Asked already.
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var due = DateTimeOffset.MinValue;
        var failures = 0;
        try
        {
            while (true)
            {
                if (DateTimeOffset.UtcNow >= due)
                {
                    try
                    {
                        await WorkAsync(stop);
                        failures = 0;
                        due = DateTimeOffset.UtcNow + Day;
                    }
                    catch (Exception e) when (!stop.IsCancellationRequested)
                    {
                        log.LogInformation("Not done: {Error}", e.Message);
                        due = DateTimeOffset.UtcNow + Retry(++failures);
                    }
                }
                // Looks at the clock at least hourly, so sleep or a changed clock can't hold it up for long.
                var wait = due - DateTimeOffset.UtcNow;
                if (wait > Day) due = DateTimeOffset.UtcNow + Day;
                if (await soon.WaitAsync(wait < TimeSpan.Zero ? TimeSpan.Zero : wait > MaxWait ? MaxWait : wait, stop)) due = DateTimeOffset.MinValue;
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Stopping.
        }
    }

    /// <summary>30 seconds, then twice as long each time, up to an hour.</summary>
    internal static TimeSpan Retry(int failures) => TimeSpan.FromSeconds(Math.Min(30 * Math.Pow(2, failures - 1), MaxWait.TotalSeconds));
}
