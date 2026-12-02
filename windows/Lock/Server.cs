namespace KeepTomorrow.Lock;

/// <summary>Our server (server/README.md). Debug builds talk to <c>wrangler dev</c> on this PC instead.</summary>
public static class Server
{
#if DEBUG
    public const string Url = "http://127.0.0.1:8787";
#else
    public const string Url = "https://keeptomorrow.app";
#endif

    /// <summary>A client for our server. It names itself only as KeepTomorrow.</summary>
    public static HttpClient Client(HttpMessageHandler? handler = null)
    {
        var client = handler is null ? new HttpClient() : new HttpClient(handler);
        client.BaseAddress = new Uri(Url);
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KeepTomorrow");
        return client;
    }
}
