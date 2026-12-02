using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using static KeepTomorrow.Tests.TestData;

namespace KeepTomorrow.Tests;

/// <summary>Runs the server on a loopback port against a fake upstream. Nothing leaves the machine.</summary>
public sealed class DnsServerTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly FakeUpstream upstream = OnFreePort(port => new FakeUpstream(port));
    private readonly CancellationTokenSource stop = new();
    private readonly DnsServer server;
    private IReadOnlyList<IPEndPoint> upstreamServers;

    public DnsServerTests()
    {
        upstreamServers = [upstream.Endpoint];
        server = OnFreePort(port => new DnsServer(new IPEndPoint(IPAddress.Loopback, port), Blocklist.Parse(["csgoroll.com"]), () => upstreamServers));
        _ = server.RunAsync(stop.Token);
    }

    /// <summary>
    /// Both servers need one port for UDP and TCP. A port Windows hands out for one may be reserved
    /// for the other (e.g. by Hyper-V), so this tries random ones below the range it hands out.
    /// </summary>
    private static T OnFreePort<T>(Func<int, T> create)
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                return create(Random.Shared.Next(20_000, 40_000));
            }
            catch (SocketException) when (tries < 10)
            {
                // Taken or reserved.
            }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        server.Dispose();
        upstream.Dispose();
    }

    [Fact]
    public async Task BlocksWithoutAskingUpstream()
    {
        Assert.Equal(3, Rcode(await AskUdp(Query("www.csgoroll.com"))));
        Assert.Equal(3, Rcode(await AskTcp(Query("csgoroll.com"))));
        Assert.Equal(0, upstream.Queries);
    }

    [Fact]
    public async Task PassesOtherNamesUpstreamOverTheSameTransport()
    {
        var query = Query("example.com");
        Assert.Equal(FakeUpstream.Reply(query, overTcp: false), await AskUdp(query));
        Assert.Equal(FakeUpstream.Reply(query, overTcp: true), await AskTcp(query));
        Assert.Equal(2, upstream.Queries);
    }

    [Fact]
    public async Task ShortensCacheTimesOfForwardedAnswers()
    {
        var query = Answer("example.com", 3600);
        query[2] = 0x01; // A query that carries an answer, which the fake upstream sends back as its own.
        Assert.Equal(60u, Ttl(await AskUdp(query)));
    }

    [Fact]
    public async Task TurnsOffFirefoxDnsOverHttps() =>
        Assert.Equal(3, Rcode(await AskUdp(Query("use-application-dns.net"))));

    [Fact]
    public async Task SkipsAServerThatDoesNotAnswer()
    {
        using var closed = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var dead = (IPEndPoint)closed.Client.LocalEndPoint!;
        closed.Dispose();
        upstreamServers = [dead, upstream.Endpoint];
        var query = Query("example.com");
        Assert.Equal(FakeUpstream.Reply(query, overTcp: false), await AskUdp(query));
    }

    [Fact]
    public async Task UsesANewListRightAway()
    {
        server.Blocklist = Blocklist.Parse(["example.com"]);
        Assert.Equal(3, Rcode(await AskUdp(Query("example.com"))));
    }

    [Fact]
    public async Task ClosesTcpConnectionsOverTheLimit()
    {
        var idle = new List<TcpClient>();
        for (var i = 0; i < DnsServer.MaxTcpClients; i++) idle.Add(await Connect());
        using (var extra = await Connect())
        {
            // Closed at once, long before the idle timeout.
            Assert.Equal(0, await extra.GetStream().ReadAsync(new byte[1]).AsTask().WaitAsync(Wait));
        }
        Assert.Equal(3, Rcode(await AskUdp(Query("csgoroll.com"))));

        idle.ForEach(client => client.Dispose());
        Assert.Equal(3, Rcode(await AskTcpOnceFree(Query("csgoroll.com"))));
    }

    private async Task<TcpClient> Connect()
    {
        var client = new TcpClient();
        await client.ConnectAsync(server.Endpoint);
        return client;
    }

    /// <summary>Asks again while the server hasn't yet seen earlier connections close.</summary>
    private async Task<byte[]> AskTcpOnceFree(byte[] query)
    {
        var until = DateTime.UtcNow + Wait;
        while (true)
        {
            try
            {
                return await AskTcp(query);
            }
            catch (IOException) when (DateTime.UtcNow < until)
            {
                await Task.Delay(50);
            }
        }
    }

    private async Task<byte[]> AskUdp(byte[] query)
    {
        using var client = new UdpClient();
        client.Connect(server.Endpoint);
        await client.SendAsync(query);
        return (await client.ReceiveAsync().WaitAsync(Wait)).Buffer;
    }

    private async Task<byte[]> AskTcp(byte[] query)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(server.Endpoint);
        var stream = client.GetStream();
        await FakeUpstream.Write(stream, query);
        return await FakeUpstream.Read(stream).WaitAsync(Wait);
    }

    /// <summary>Answers every query with an empty "no error" reply, marked by transport, and counts them.</summary>
    private sealed class FakeUpstream : IDisposable
    {
        private readonly UdpClient udp;
        private readonly TcpListener tcp;
        private int queries;

        public FakeUpstream(int port)
        {
            udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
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
            _ = ServeUdp();
            _ = ServeTcp();
        }

        public IPEndPoint Endpoint => (IPEndPoint)udp.Client.LocalEndPoint!;

        public int Queries => queries;

        /// <summary>Over TCP the reply also has the "authoritative" bit, so tests can tell them apart.</summary>
        public static byte[] Reply(byte[] query, bool overTcp)
        {
            var reply = (byte[])query.Clone();
            reply[2] |= (byte)(overTcp ? 0x84 : 0x80);
            return reply;
        }

        public static async Task Write(Stream stream, byte[] message)
        {
            var length = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)message.Length);
            await stream.WriteAsync(length);
            await stream.WriteAsync(message);
        }

        public static async Task<byte[]> Read(Stream stream)
        {
            var length = new byte[2];
            await stream.ReadExactlyAsync(length);
            var message = new byte[BinaryPrimitives.ReadUInt16BigEndian(length)];
            await stream.ReadExactlyAsync(message);
            return message;
        }

        public void Dispose()
        {
            udp.Dispose();
            tcp.Stop();
        }

        private async Task ServeUdp()
        {
            try
            {
                while (true)
                {
                    var request = await udp.ReceiveAsync();
                    Interlocked.Increment(ref queries);
                    await udp.SendAsync(Reply(request.Buffer, overTcp: false), request.RemoteEndPoint);
                }
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                // Stopped.
            }
        }

        private async Task ServeTcp()
        {
            try
            {
                while (true)
                {
                    using var client = await tcp.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var query = await Read(stream);
                    Interlocked.Increment(ref queries);
                    await Write(stream, Reply(query, overTcp: true));
                }
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or IOException)
            {
                // Stopped.
            }
        }
    }
}
