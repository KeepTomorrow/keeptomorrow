using System.Net;
using System.Text;

namespace KeepTomorrow.Tests;

/// <summary>Stands in for our server inside the test process, so nothing goes over the network.</summary>
internal sealed class FakeServer(Func<FakeServer.Asked, (int Status, byte[] Body)> answer) : HttpMessageHandler
{
    public FakeServer(Func<Asked, (int Status, string Body)> answer) : this(asked =>
    {
        var (status, body) = answer(asked);
        return (status, Encoding.UTF8.GetBytes(body));
    })
    {
    }

    public sealed record Asked(string Method, string Path, string? Authorization, string UserAgent, string? ContentType, string Body)
    {
        public override string ToString() => $"{Method} {Path}";
    }

    /// <summary>False to fail every request, as without a network.</summary>
    public bool Online { get; set; } = true;

    /// <summary>The time the answers carry in their Date header, as servers do.</summary>
    public DateTimeOffset? Date { get; set; }

    public List<Asked> Requests { get; } = [];

    /// <summary>What was asked, as "METHOD /path".</summary>
    public List<string> Calls => [.. Requests.Select(asked => asked.ToString())];

    /// <summary>A client set up like the apps' own, talking to this server.</summary>
    public HttpClient Client() => Server.Client(this);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        if (!Online) throw new HttpRequestException("Offline");
        var asked = new Asked(request.Method.Method, request.RequestUri!.AbsolutePath, request.Headers.Authorization?.ToString(),
            request.Headers.UserAgent.ToString(), request.Content?.Headers.ContentType?.MediaType,
            request.Content is null ? "" : await request.Content.ReadAsStringAsync(stop));
        lock (Requests) Requests.Add(asked);
        var (status, body) = answer(asked);
        return new HttpResponseMessage((HttpStatusCode)status) { Content = new ByteArrayContent(body), Headers = { Date = Date } };
    }
}
