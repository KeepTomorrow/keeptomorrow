using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using KeepTomorrow.Lock;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KeepTomorrow.Service;

/// <summary>
/// Answers the app over a local named pipe: one request, one response per connection. Any signed-in
/// user may ask; what they may do is decided by the lock rules, not by who they are.
/// </summary>
internal sealed class PipeServer(WindowsLock windowsLock, ILogger<PipeServer> log) : BackgroundService
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var pipe = NamedPipeServerStreamAcl.Create(Protocol.PipeName, PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, Security());
            try
            {
                await pipe.WaitForConnectionAsync(stop);
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync();
                return;
            }
            _ = Serve(pipe, stop);
        }
    }

    private async Task Serve(NamedPipeServerStream pipe, CancellationToken stop)
    {
        await using var _ = pipe;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(ReadTimeout);
            using var reader = new StreamReader(pipe, Protocol.Utf8, leaveOpen: true);
            if (await reader.ReadLineAsync(timeout.Token) is not { } line) return; // The client left without asking.
            var request = Parse(line);
            var caller = "";
            pipe.RunAsClient(() => caller = WindowsIdentity.GetCurrent(TokenAccessLevels.Query).User!.Value);
            var response = request is null ? new Response(false, "Unreadable request.") : Answer(request, caller);
            await using var writer = new StreamWriter(pipe, Protocol.Utf8, leaveOpen: true);
            await writer.WriteLineAsync(JsonSerializer.Serialize(response, Protocol.Json));
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            // A broken or slow client.
        }
    }

    /// <summary>The request on one line, or null for anything else, including the JSON <c>null</c>.</summary>
    internal static Request? Parse(string line)
    {
        try
        {
            return JsonSerializer.Deserialize<Request>(line, Protocol.Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private Response Answer(Request request, string caller)
    {
        try
        {
            return windowsLock.Handle(request, caller);
        }
        catch (Exception e)
        {
            log.LogError(e, "{Command} failed", request.Command);
            return new Response(false, "Something went wrong. Please try again.");
        }
    }

    /// <summary>Signed-in users may connect, but only SYSTEM may run a pipe with this name.</summary>
    private static PipeSecurity Security()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }
}
