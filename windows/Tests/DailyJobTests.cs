using KeepTomorrow.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace KeepTomorrow.Tests;

public class DailyJobTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private sealed class Job(Action work) : DailyJob(NullLogger.Instance)
    {
        protected override Task WorkAsync(CancellationToken stop)
        {
            work();
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task RunsAtStartAndRightAfterAChange()
    {
        var runs = new SemaphoreSlim(0);
        using var job = new Job(() =>
        {
            runs.Release();
            throw new HttpRequestException("Offline");
        });
        await job.StartAsync(CancellationToken.None);
        Assert.True(await runs.WaitAsync(Wait));
        job.Soon();
        Assert.True(await runs.WaitAsync(Wait)); // A change goes out at once, even while it waits to try again.
        await job.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void WaitsLongerAfterEachFailure() =>
        Assert.Equal(new double[] { 30, 60, 120, 240, 480, 960, 1920, 3600, 3600 }, Enumerable.Range(1, 9).Select(n => DailyJob.Retry(n).TotalSeconds));
}
