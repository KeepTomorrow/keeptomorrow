using System.Text.Json;
using KeepTomorrow.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace KeepTomorrow.Tests;

/// <summary>Waiting periods count by our server's clock, as this PC's can be set ahead.</summary>
public sealed class ServerClockTests : IDisposable
{
    private static readonly DateTimeOffset ServerTime = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly string folder = Directory.CreateTempSubdirectory("KeepTomorrowTest-").FullName;
    private readonly FakeServer server = new(_ => (200, "")) { Date = ServerTime };

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public async Task KnowsTheTimeOnceTheServerAnswered()
    {
        using var clock = new ServerClock(server);
        server.Online = false;
        await clock.AskAsync();
        Assert.Null(clock.Now());

        server.Online = true;
        await clock.AskAsync();
        Assert.InRange(clock.Now()!.Value - ServerTime, TimeSpan.Zero, TimeSpan.FromMinutes(1)); // Counted on from the answer.
        Assert.Equal(["HEAD /"], server.Calls);
    }

    [Fact]
    public void RefusesAnUnlockRequestWithoutTheServersTime()
    {
        server.Online = false;
        var locked = new LockState { Mode = UnlockMode.WaitingPeriod };
        File.WriteAllBytes(Path.Combine(folder, "lock.json"), JsonSerializer.SerializeToUtf8Bytes(locked, Protocol.Json));
        var store = new LockStore(folder);
        var windowsLock = new WindowsLock(store, new Alerts(store, new Api(new HttpClient())), new Lists(folder, new HttpClient()), new SafetyNet(store),
            new ServerClock(server), NullLogger<WindowsLock>.Instance);

        Assert.False(windowsLock.Handle(new Request(Command.RequestUnlock), "").Ok);
        Assert.Null(store.Load()!.UnlockRequestedAt);
    }
}
