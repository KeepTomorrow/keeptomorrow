using System.IO.Pipes;
using System.Text.Json;

namespace KeepTomorrow.Tests;

/// <summary>Runs a stand-in for the service on a pipe in this process. Nothing else is touched.</summary>
public class ServiceClientTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private readonly string pipe = "KeepTomorrowTest-" + Guid.NewGuid();

    [Fact]
    public async Task TalksToOurServiceInTheAgreedFormat()
    {
        var received = Serve(new Response(true, Status: new LockStatus(true, UnlockMode.TrustedPerson, Categories: [Category.Skins])));
        var answer = await new ServiceClient(pipe, () => Environment.ProcessId).SendAsync(new Request(Command.Unlock, "2580"));

        Assert.Equal("""{"command":"Unlock","pin":"2580","mode":null,"newPin":null,"categories":null,"contact":null,"level":null,"customDomains":null}""", await received.WaitAsync(Wait));
        Assert.True(answer.Ok);
        Assert.Equal([Category.Skins], answer.Status!.Categories);
    }

    [Fact]
    public async Task SendsNothingToAPipeOfAnotherProcess()
    {
        var received = Serve(new Response(true));
        var notUs = Environment.ProcessId + 4; // Process ids are multiples of 4, so this one isn't ours.
        var answer = await new ServiceClient(pipe, () => notUs).SendAsync(new Request(Command.Unlock, "2580"));

        Assert.Null(await received.WaitAsync(Wait)); // The PIN never reached it.
        Assert.False(answer.Ok);
        Assert.Null(answer.Status);
    }

    [Fact]
    public async Task SaysSoWhenTheServiceIsNotRunning()
    {
        var answer = await new ServiceClient(pipe, () => null).SendAsync(new Request(Command.Status));
        Assert.False(answer.Ok);
        Assert.Null(answer.Status);
    }

    [Fact]
    public void FindsTheProcessOfARunningService()
    {
        // Only reads service status: RpcSs runs on every Windows PC.
        Assert.True(ServiceClient.ServiceProcessId("RpcSs") > 0);
        Assert.Null(ServiceClient.ServiceProcessId("KeepTomorrowTestNoSuchService"));
    }

    [Fact]
    public void ReadsRequestsTheWayTheSandboxScriptWritesThem()
    {
        var request = JsonSerializer.Deserialize<Request>("""{"command":"SetCategories","categories":["Skins"]}""", Protocol.Json)!;
        Assert.Equal(Command.SetCategories, request.Command);
        Assert.Equal([Category.Skins], request.Categories);
    }

    /// <summary>Answers one request. Returns the line it got, or null if the client sent nothing.</summary>
    private async Task<string?> Serve(Response answer)
    {
        await using var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await server.WaitForConnectionAsync();
        using var reader = new StreamReader(server);
        var line = await reader.ReadLineAsync();
        if (line is not null)
        {
            await using var writer = new StreamWriter(server, leaveOpen: true);
            await writer.WriteLineAsync(JsonSerializer.Serialize(answer, Protocol.Json));
        }
        return line;
    }
}
