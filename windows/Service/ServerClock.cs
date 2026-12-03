using KeepTomorrow.Lock;

namespace KeepTomorrow.Service;

/// <summary>
/// Our server's time, from the Date header of its answers. Waiting periods count by it, because this PC's own
/// clock can be set ahead in the BIOS. Every request to our server goes through here, so list updates and
/// check-ins keep it current, and it's counted on from the last answer until the service stops.
/// </summary>
internal sealed class ServerClock(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(10);

    private volatile Heard? heard;

    public ServerClock() : this(new SocketsHttpHandler())
    {
    }

    private sealed record Heard(DateTimeOffset Time, long Ticks);

    /// <summary>The server's time now, or null if it hasn't answered since the service started.</summary>
    public DateTimeOffset? Now() => heard is { } last ? last.Time + TimeSpan.FromMilliseconds(Environment.TickCount64 - last.Ticks) : null;

    /// <summary>Asks the server for its time. Any answer will do.</summary>
    public async Task AskAsync()
    {
        using var timeout = new CancellationTokenSource(AskTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Head, Server.Url);
        request.Headers.UserAgent.ParseAdd(Server.UserAgent);
        try
        {
            using var response = await SendAsync(request, timeout.Token);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            // Offline: still unknown.
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        var response = await base.SendAsync(request, stop);
        if (response.Headers.Date is { } date) heard = new(date, Environment.TickCount64);
        return response;
    }
}
