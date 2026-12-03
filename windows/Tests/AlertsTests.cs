using System.Text.Json;
using KeepTomorrow.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace KeepTomorrow.Tests;

/// <summary>The service's side of the trusted-person emails, against a stand-in for our server.</summary>
public class AlertsTests
{
    private const string Id = "0b6f3c1e-5d2a-4e8f-9a7b-1c2d3e4f5a6b";
    private const string Device = "/api/devices/" + Id;
    private static readonly string Secret = string.Concat(Enumerable.Repeat("ab", 32));
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly LockState locked = new() { Mode = UnlockMode.TrustedPerson };
    private int trustedAnswer = 200;
    private bool confirmed;

    /// <summary>Our server, as far as the service needs it. It knows the device with <see cref="Secret"/> only.</summary>
    private FakeServer NewServer() => new(asked => asked switch
    {
        { Method: "POST", Path: "/api/devices" } => (201, $$"""{"id":"{{Id}}","secret":"{{Secret}}"}"""),
        _ when asked.Authorization != "Bearer " + Secret => (401, """{"error":"unauthorized"}"""),
        _ when asked.Path.EndsWith("/trusted") => (trustedAnswer, "{}"),
        { Method: "GET" } => (200, """{"trusted":{"email":"sam@example.com","name":null,"confirmed":""" + (confirmed ? "true}}" : "false}}")),
        _ => (200, """{"ok":true}"""),
    });

    /// <summary>The user chose Sam, and maybe the PC registered already.</summary>
    private static (AlertChoice, ServerState) Chosen(Api.Device? registered = null) => (
        new AlertChoice { Contact = new("sam@example.com", "Alex", Consent: true), ConfirmsWanted = 1 },
        new ServerState { Device = registered, ConfirmsSent = registered is null ? 0 : 1 });

    private static Task Sync(FakeServer server, AlertChoice choice, ServerState state, LockState? lockState, DateTimeOffset? at = null) =>
        Alerts.SyncAsync(choice, state, lockState, new Api(server.Client()), at ?? Now, () => { }, CancellationToken.None);

    private static IEnumerable<string> Events(FakeServer server) =>
        server.Requests.Where(asked => asked.Path.EndsWith("/events")).Select(asked => asked.Body);

    [Fact]
    public async Task RegistersAndAsksTheTrustedPersonToConfirm()
    {
        var server = NewServer();
        var (choice, state) = Chosen();
        Assert.Equal(Trusted.Sending, Alerts.Status(choice, state)?.State);
        await Sync(server, choice, state, locked);
        Assert.Equal(["POST /api/devices", $"PUT {Device}/trusted", $"POST {Device}/check-in", $"GET {Device}"], server.Calls);
        Assert.Equal("""{"email":"sam@example.com","name":"Alex"}""", server.Requests[1].Body);
        Assert.Equal(Secret, state.Device?.Secret);
        Assert.Equal(Trusted.Waiting, Alerts.Status(choice, state)?.State);

        confirmed = true;
        await Sync(server, choice, state, locked);
        Assert.Equal([$"POST {Device}/check-in", $"GET {Device}"], server.Calls[4..]);
        Assert.Equal(Trusted.Confirmed, Alerts.Status(choice, state)?.State);
    }

    [Fact]
    public async Task KeepsWhatItCouldNotSendForLater()
    {
        var server = NewServer();
        var (choice, state) = Chosen();
        server.Online = false;
        await Assert.ThrowsAsync<HttpRequestException>(() => Sync(server, choice, state, locked));
        Assert.Null(state.Device);
        Assert.Equal(Trusted.Sending, Alerts.Status(choice, state)?.State);

        server.Online = true;
        await Sync(server, choice, state, locked);
        Assert.Equal(Trusted.Waiting, Alerts.Status(choice, state)?.State);
    }

    [Fact]
    public async Task RegistersAgainWhenTheServerForgotThePC()
    {
        var server = NewServer();
        var (choice, state) = Chosen(new(Id, string.Concat(Enumerable.Repeat("cd", 32))));
        state.Trusted = Trusted.Confirmed;
        await Sync(server, choice, state, locked);
        Assert.Equal([$"POST {Device}/check-in", "POST /api/devices", $"PUT {Device}/trusted", $"POST {Device}/check-in", $"GET {Device}"], server.Calls);
        Assert.Equal(Secret, state.Device?.Secret);
        Assert.Equal(Trusted.Waiting, Alerts.Status(choice, state)?.State); // A new confirm email.
    }

    [Fact]
    public async Task SaysWhenTheConfirmEmailDidNotGoOut()
    {
        var server = NewServer();
        var (choice, state) = Chosen();
        trustedAnswer = 429;
        await Sync(server, choice, state, locked); // Not tried again before the daily check-in.
        Assert.Equal(Trusted.Limited, Alerts.Status(choice, state)?.State);
        Assert.Equal(["POST /api/devices", $"PUT {Device}/trusted", $"POST {Device}/check-in"], server.Calls);

        trustedAnswer = 502;
        await Assert.ThrowsAnyAsync<IOException>(() => Sync(server, choice, state, locked)); // Tried again soon.
        Assert.Equal(Trusted.NotSent, Alerts.Status(choice, state)?.State);
        choice.Contact = new("kim@example.com", null, Consent: true);
        choice.ConfirmsWanted++; // Not tried yet.
        Assert.Equal(Trusted.Sending, Alerts.Status(choice, state)?.State);

        trustedAnswer = 200;
        await Sync(server, choice, state, locked);
        Assert.Equal(Trusted.Waiting, Alerts.Status(choice, state)?.State);
        choice.ConfirmsWanted++; // "Send the confirm email again"
        Assert.Equal(Trusted.Sending, Alerts.Status(choice, state)?.State);
    }

    [Fact]
    public async Task ShowsWhenTheTrustedPersonStoppedTheEmails()
    {
        var (choice, state) = Chosen(new(Id, Secret));
        await Sync(new FakeServer(_ => (200, """{"trusted":null}""")), choice, state, locked);
        Assert.Equal(Trusted.Stopped, Alerts.Status(choice, state)?.State);
    }

    [Fact]
    public async Task TellsTheServerAboutUnlockRequests()
    {
        var server = NewServer();
        var (choice, state) = Chosen(new(Id, Secret));
        var lockState = new LockState { Mode = UnlockMode.TrustedPerson, UnlockRequestedAt = Now };
        await Sync(server, choice, state, lockState);
        await Sync(server, choice, state, lockState, Now.AddDays(1)); // Once per request.
        lockState.UnlockRequestedAt = null;
        await Sync(server, choice, state, lockState);
        lockState.UnlockRequestedAt = Now.AddDays(-5); // Sent late: the server hears the days still to wait.
        await Sync(server, choice, state, lockState);
        await Sync(server, choice, state, lockState, Now.AddDays(30)); // Lapsed, two days after it opened.
        lockState.UnlockRequestedAt = Now.AddDays(-31); // Sent once it's open already.
        await Sync(server, choice, state, lockState);
        Assert.Equal(
            [
                """{"type":"unlock_requested","days":30}""",
                """{"type":"unlock_cancelled"}""",
                """{"type":"unlock_requested","days":25}""",
                """{"type":"unlock_cancelled"}""",
                """{"type":"unlock_requested","days":0}""",
            ],
            Events(server));
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(2, 32)]
    public async Task ReportsRemainingDaysWhenTheRequestClockIsAhead(int wholeDaysAhead, int expectedDays)
    {
        var server = NewServer();
        var (choice, state) = Chosen(new(Id, Secret));
        Unlock.Request(locked, Now.AddDays(wholeDaysAhead).AddMilliseconds(500));

        await Sync(server, choice, state, locked, Now);

        Assert.Equal($$"""{"type":"unlock_requested","days":{{expectedDays}}}""", Assert.Single(Events(server)));
    }

    [Fact]
    public async Task TellsTheServerAboutANewRequestMadeBeforeItHeardTheOldOneEnded()
    {
        var server = NewServer();
        var (choice, state) = Chosen(new(Id, Secret));
        var lockState = new LockState { Mode = UnlockMode.TrustedPerson, UnlockRequestedAt = Now };
        await Sync(server, choice, state, lockState);
        lockState.UnlockRequestedAt = Now.AddDays(32); // It lapsed, and the user asked again, before a sync.
        await Sync(server, choice, state, lockState, Now.AddDays(32));
        lockState.UnlockRequestedAt = Now.AddDays(33); // A change with the PIN ended it, and the user asked again.
        await Sync(server, choice, state, lockState, Now.AddDays(33));
        Assert.Equal(
            [
                """{"type":"unlock_requested","days":30}""",
                """{"type":"unlock_cancelled"}""",
                """{"type":"unlock_requested","days":30}""",
                """{"type":"unlock_cancelled"}""",
                """{"type":"unlock_requested","days":30}""",
            ],
            Events(server));
    }

    [Fact]
    public async Task DeletesThePCWhenTheLockIsRemoved()
    {
        var server = NewServer();
        var (choice, state) = Chosen(new(Id, Secret));
        choice.Contact = null;
        choice.Removals = 1;
        await Sync(server, choice, state, null);
        await Sync(server, choice, state, null);
        Assert.Equal([$"DELETE {Device}"], server.Calls);
        Assert.Null(state.Device);
    }

    [Fact]
    public async Task EndsTheTrustedPersonFirstWhenSwitchingToAWaitingPeriod()
    {
        var server = NewServer();
        var (choice, state) = Chosen(new(Id, Secret));
        choice.Contact = null;
        await Sync(server, choice, state, new LockState { Mode = UnlockMode.WaitingPeriod });
        Assert.Equal([$"PATCH {Device}", $"DELETE {Device}"], server.Calls);
        Assert.Equal("""{"mode":"waiting"}""", server.Requests[0].Body);
        Assert.Null(state.Device);
    }

    [Fact]
    public async Task DeletesTheOldPCFirstWhenLockedAgainBeforeItCouldSync()
    {
        var server = NewServer();
        var (choice, state) = Chosen(new(Id, Secret));
        choice.Contact = new("kim@example.com", null, Consent: true);
        choice.ConfirmsWanted = 2;
        choice.Removals = 1;
        await Sync(server, choice, state, locked);
        Assert.Equal([$"DELETE {Device}", "POST /api/devices", $"PUT {Device}/trusted", $"POST {Device}/check-in", $"GET {Device}"], server.Calls);
        Assert.Equal("""{"email":"kim@example.com","name":null}""", server.Requests[2].Body);
    }

    [Fact]
    public async Task ForgetsAPCTheServerForgotAlready()
    {
        var server = NewServer();
        var state = new ServerState { Device = new(Id, string.Concat(Enumerable.Repeat("cd", 32))) };
        await Sync(server, new AlertChoice { Removals = 1 }, state, null);
        Assert.Equal([$"DELETE {Device}"], server.Calls);
        Assert.Null(state.Device);
    }

    [Fact]
    public async Task SendsNothingWithoutConsent()
    {
        var server = NewServer();
        await Sync(server, new AlertChoice(), new ServerState(), locked);
        var (choice, state) = Chosen();
        await Sync(server, choice, state, new LockState { Mode = UnlockMode.WaitingPeriod });
        await Sync(server, choice, state, null);
        Assert.Empty(server.Calls);
    }

    [Fact]
    public void AsksTheSamePersonAgainOnlyAfterTheyStopped()
    {
        var (choice, state) = Chosen(new(Id, Secret));
        Assert.False(Alerts.MustSend(choice, state, new("sam@example.com", "Alex", true)));
        Assert.True(Alerts.MustSend(choice, state, new("sam@example.com", null, true)));
        Assert.True(Alerts.MustSend(choice, state, new("kim@example.com", "Alex", true)));
        Assert.True(Alerts.MustSend(choice, state, null));
        state.Trusted = Trusted.Stopped;
        Assert.True(Alerts.MustSend(choice, state, new("sam@example.com", "Alex", true)));
    }

    [Fact]
    public async Task ADamagedFileNeverBlocksTheLock()
    {
        var folder = Directory.CreateTempSubdirectory("KeepTomorrowTest-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "alerts.json"), new byte[100]); // Zeros, as a power cut can leave.
            var alerts = new Alerts(new LockStore(folder), new Api(NewServer().Client()));
            Assert.Null(alerts.Status());
            await Assert.ThrowsAsync<JsonException>(() => alerts.SyncAsync(locked, Now, CancellationToken.None)); // So check-ins stop.
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AsksTheServerOnlyWhenTheAppComesToTheFront()
    {
        var folder = Directory.CreateTempSubdirectory("KeepTomorrowTest-").FullName;
        try
        {
            var (choice, state) = Chosen(new(Id, Secret)); // Waiting for Sam to confirm.
            File.WriteAllBytes(Path.Combine(folder, "alerts.json"), JsonSerializer.SerializeToUtf8Bytes(choice, Protocol.Json));
            File.WriteAllBytes(Path.Combine(folder, "server.json"), JsonSerializer.SerializeToUtf8Bytes(state, Protocol.Json));
            var store = new LockStore(folder);
            var alerts = new Alerts(store, new Api(NewServer().Client()));
            var windowsLock = new WindowsLock(store, alerts, new Lists(folder, new HttpClient()), new SafetyNet(store), new ServerClock(),
                NullLogger<WindowsLock>.Instance);
            var asked = 0;
            alerts.Changed += () => asked++;

            windowsLock.Handle(new Request(Command.Status), ""); // The app's timer.
            Assert.Equal(0, asked);
            windowsLock.Handle(new Request(Command.Refresh), "");
            windowsLock.Handle(new Request(Command.Refresh), "");
            Assert.Equal(1, asked); // At most once a minute.
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void SurvivesSavingAsJson()
    {
        var (choice, state) = Chosen(new(Id, Secret));
        var savedChoice = JsonSerializer.Deserialize<AlertChoice>(JsonSerializer.Serialize(choice, Protocol.Json), Protocol.Json)!;
        var savedState = JsonSerializer.Deserialize<ServerState>(JsonSerializer.Serialize(state, Protocol.Json), Protocol.Json)!;
        Assert.Equal(choice.Contact, savedChoice.Contact);
        Assert.Equal(new Api.Device(Id, Secret), savedState.Device);
        Assert.Equal(Trusted.Waiting, Alerts.Status(savedChoice, savedState)?.State);
    }
}
