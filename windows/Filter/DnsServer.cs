using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace KeepTomorrow.Filter;

/// <summary>
/// A local DNS server. It answers blocked names with NXDOMAIN and passes everything else to the
/// network's own DNS servers. It serves UDP and TCP, because Windows retries large answers over TCP.
/// </summary>
public sealed class DnsServer : IDisposable
{
    /// <summary>Firefox turns off its built-in DNS-over-HTTPS when this name doesn't exist.</summary>
    private const string FirefoxDohCanary = "use-application-dns.net";
    private const int MaxInFlight = 256;
    internal const int MaxTcpClients = 64; // Counted apart from UDP, so idle connections can't hold up lookups.
    private const uint MaxTtl = 60; // Seconds. New lists reach names Windows has cached within a minute.
    private static readonly TimeSpan UpstreamTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(10);

    private readonly UdpClient udp;
    private readonly TcpListener tcp;
    private readonly Func<IReadOnlyList<IPEndPoint>> upstream;
    private readonly SemaphoreSlim inFlight = new(MaxInFlight);
    private readonly SemaphoreSlim tcpClients = new(MaxTcpClients);
    private volatile Blocklist blocklist;

    /// <param name="upstream">The servers to ask for names that aren't blocked, best first.</param>
    public DnsServer(IPEndPoint endpoint, Blocklist blocklist, Func<IReadOnlyList<IPEndPoint>> upstream)
    {
        this.blocklist = blocklist;
        this.upstream = upstream;
        udp = new UdpClient(endpoint);
        Endpoint = (IPEndPoint)udp.Client.LocalEndPoint!;
        tcp = new TcpListener(Endpoint);
        try
        {
            tcp.Start();
        }
        catch
        {
            udp.Dispose();
            throw;
        }
    }

    public IPEndPoint Endpoint { get; }

    /// <summary>Swapped in one step when the lists change.</summary>
    public Blocklist Blocklist
    {
        get => blocklist;
        set => blocklist = value;
    }

    public Task RunAsync(CancellationToken stop) => Task.WhenAll(ServeUdp(stop), ServeTcp(stop));

    public void Dispose()
    {
        udp.Dispose();
        tcp.Stop();
    }

    /// <summary>The answer to one query, or null to stay silent and let the client retry.</summary>
    private async Task<byte[]?> AnswerAsync(byte[] query, bool overTcp, CancellationToken stop)
    {
        if (Dns.ParseQuestion(query) is not { } question) return null;
        if (question.Name == FirefoxDohCanary || blocklist.IsBlocked(question.Name)) return Dns.Nxdomain(query, question);
        foreach (var server in upstream())
        {
            try
            {
                return Dns.CapTtls(overTcp ? await AskTcp(server, query, stop) : await AskUdp(server, query, stop), MaxTtl);
            }
            catch (Exception e) when (e is SocketException or IOException or OperationCanceledException && !stop.IsCancellationRequested)
            {
                // Try the next server.
            }
        }
        return null;
    }

    private async Task ServeUdp(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            UdpReceiveResult request;
            try
            {
                request = await udp.ReceiveAsync(stop);
            }
            catch (SocketException)
            {
                continue; // Windows reports an earlier reply's "port unreachable" here.
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (!inFlight.Wait(0)) continue; // Overloaded: drop it, the client retries.
            _ = ReplyUdp(request, stop);
        }
    }

    private async Task ReplyUdp(UdpReceiveResult request, CancellationToken stop)
    {
        try
        {
            if (await AnswerAsync(request.Buffer, overTcp: false, stop) is { } answer)
            {
                await udp.SendAsync(answer, request.RemoteEndPoint, stop);
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // The client is gone or we're stopping.
        }
        finally
        {
            inFlight.Release();
        }
    }

    private async Task ServeTcp(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await tcp.AcceptTcpClientAsync(stop);
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                continue;
            }
            if (!tcpClients.Wait(0))
            {
                client.Dispose(); // Too many: close it, the client retries.
                continue;
            }
            _ = ServeTcpClient(client, stop);
        }
    }

    private async Task ServeTcpClient(TcpClient client, CancellationToken stop)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            while (true) // A client may send several queries on one connection.
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop);
                idle.CancelAfter(IdleTimeout);
                if (await ReadMessage(stream, idle.Token) is not { } query) return;
                if (await AnswerAsync(query, overTcp: true, stop) is not { } answer) return;
                await WriteMessage(stream, answer, stop);
            }
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException)
        {
            // The client is gone, idle, or we're stopping.
        }
        finally
        {
            tcpClients.Release();
        }
    }

    private static async Task<byte[]> AskUdp(IPEndPoint server, byte[] query, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(UpstreamTimeout);
        using var client = new UdpClient(server.AddressFamily);
        client.Connect(server); // Only the server's packets reach us.
        await client.SendAsync(query, timeout.Token);
        while (true)
        {
            var reply = (await client.ReceiveAsync(timeout.Token)).Buffer;
            if (reply.Length >= 2 && reply[0] == query[0] && reply[1] == query[1]) return reply;
        }
    }

    private static async Task<byte[]> AskTcp(IPEndPoint server, byte[] query, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(UpstreamTimeout);
        using var client = new TcpClient(server.AddressFamily);
        await client.ConnectAsync(server, timeout.Token);
        var stream = client.GetStream();
        await WriteMessage(stream, query, timeout.Token);
        return await ReadMessage(stream, timeout.Token) ?? throw new EndOfStreamException();
    }

    /// <summary>DNS over TCP puts a 2-byte length before each message. Null when the other side closed.</summary>
    private static async Task<byte[]?> ReadMessage(Stream stream, CancellationToken token)
    {
        var length = new byte[2];
        if (await stream.ReadAtLeastAsync(length, 2, throwOnEndOfStream: false, token) < 2) return null;
        var message = new byte[BinaryPrimitives.ReadUInt16BigEndian(length)];
        await stream.ReadExactlyAsync(message, token);
        return message;
    }

    private static async Task WriteMessage(Stream stream, byte[] message, CancellationToken token)
    {
        var framed = new byte[2 + message.Length];
        BinaryPrimitives.WriteUInt16BigEndian(framed, (ushort)message.Length);
        message.CopyTo(framed, 2);
        await stream.WriteAsync(framed, token);
    }
}
