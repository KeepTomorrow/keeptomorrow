using System.Text.Json;
using KeepTomorrow.Service;

namespace KeepTomorrow.Tests;

public class ApiTests
{
    private const string Id = "0b6f3c1e-5d2a-4e8f-9a7b-1c2d3e4f5a6b";
    private static readonly string Secret = string.Concat(Enumerable.Repeat("ab", 32));
    private static readonly Api.Device Device = new(Id, Secret);
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task RegistersWithoutSayingWhichPCItIs()
    {
        var server = new FakeServer(_ => (201, $$"""{"id":"{{Id}}","secret":"{{Secret}}"}"""));
        Assert.Equal(Device, await new Api(server.Client()).RegisterAsync(None));
        var asked = Assert.Single(server.Requests);
        Assert.Equal("POST /api/devices", asked.ToString());
        Assert.Equal("""{"platform":"windows","mode":"trusted"}""", asked.Body);
        Assert.Equal("KeepTomorrow", asked.UserAgent);
        Assert.Null(asked.Authorization);
    }

    [Theory]
    [InlineData($$"""{"id":"{{Id}}"}""")]
    [InlineData("""{"id":"../x","secret":"ab"}""")]
    public async Task RefusesARegistrationWithoutIdAndSecret(string answer) =>
        await Assert.ThrowsAsync<IOException>(() => new Api(new FakeServer(_ => (201, answer)).Client()).RegisterAsync(None));

    [Fact]
    public async Task SendsTheSecretAndJson()
    {
        var server = new FakeServer(_ => (200, """{"ok":true}"""));
        var api = new Api(server.Client());
        await api.SetTrustedAsync(Device, "sam\\\"x@example.com", "José", None);
        await api.SetTrustedAsync(Device, "sam@example.com", null, None);
        await api.UnlockRequestedAsync(Device, 30, None);
        await api.UnlockCancelledAsync(Device, None);
        await api.CheckInAsync(Device, None);
        await api.LeaveAsync(Device, None);
        await api.RemoveAsync(Device, None);
        const string path = "/api/devices/" + Id;
        Assert.Equal(
            [$"PUT {path}/trusted", $"PUT {path}/trusted", $"POST {path}/events", $"POST {path}/events", $"POST {path}/check-in", $"PATCH {path}", $"DELETE {path}"],
            server.Calls);
        var first = JsonDocument.Parse(server.Requests[0].Body).RootElement;
        Assert.Equal("sam\\\"x@example.com", first.GetProperty("email").GetString());
        Assert.Equal("José", first.GetProperty("name").GetString());
        Assert.Equal(
            ["""{"email":"sam@example.com","name":null}""", """{"type":"unlock_requested","days":30}""", """{"type":"unlock_cancelled"}""", "{}", """{"mode":"waiting"}""", ""],
            server.Requests.Skip(1).Select(asked => asked.Body));
        Assert.All(server.Requests, asked => Assert.Equal("Bearer " + Secret, asked.Authorization));
        Assert.All(server.Requests.SkipLast(1), asked => Assert.Equal("application/json", asked.ContentType));
    }

    [Fact]
    public async Task SendsOptionalLocaleWhenSettingTrustedPerson()
    {
        var server = new FakeServer(_ => (200, """{"ok":true}"""));
        await new Api(server.Client()).SetTrustedAsync(Device, "sam@example.com", "Alex", None, "de");
        Assert.Equal("""{"email":"sam@example.com","name":"Alex","locale":"de"}""", Assert.Single(server.Requests).Body);
    }

    [Fact]
    public async Task ReadsWhetherTheTrustedPersonConfirmed()
    {
        var trusted = "null";
        var server = new FakeServer(_ => (200, $$"""{"platform":"windows","mode":"trusted","unlock_ready_at":null,"trusted":{{trusted}},"recovery":null}"""));
        var api = new Api(server.Client());
        Assert.Null(await api.ConfirmedAsync(Device, None));
        trusted = """{"email":"sam@example.com","name":"Alex","confirmed":false}""";
        Assert.False(await api.ConfirmedAsync(Device, None));
        trusted = """{"email":"sam@example.com","name":null,"confirmed":true}""";
        Assert.True(await api.ConfirmedAsync(Device, None));
        Assert.Equal($"GET /api/devices/{Id}", server.Calls[^1]);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(429)]
    [InlineData(502)]
    public async Task SaysWhatTheServerRefused(int code)
    {
        var refused = await Assert.ThrowsAsync<Api.Refused>(() => new Api(new FakeServer(_ => (code, """{"error":"no"}""")).Client()).CheckInAsync(Device, None));
        Assert.Equal(code, refused.Code);
    }
}
