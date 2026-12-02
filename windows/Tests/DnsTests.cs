using static KeepTomorrow.Tests.TestData;

namespace KeepTomorrow.Tests;

public class DnsTests
{
    [Fact]
    public void ReadsTheName() =>
        Assert.Equal("www.example.com", Dns.ParseQuestion(Query("WWW.Example.com", type: 28))?.Name);

    [Fact]
    public void NxdomainAnswersTheSameQuestion()
    {
        var query = Query("example.com", id: 0xbeef);
        var reply = Dns.Nxdomain(query, Dns.ParseQuestion(query)!.Value);
        Assert.Equal(0xbeef, Dns.U16(reply, 0));
        Assert.Equal(0x8183, Dns.U16(reply, 2)); // Response, recursion desired + available, NXDOMAIN
        Assert.Equal(1, Dns.U16(reply, 4));
        Assert.Equal(0, Dns.U16(reply, 6));
        Assert.Equal(query[12..], reply[12..]);
    }

    [Fact]
    public void CapsCacheTimes()
    {
        Assert.Equal(60u, Ttl(Dns.CapTtls(Answer("example.com", 3600), 60)));
        Assert.Equal(30u, Ttl(Dns.CapTtls(Answer("example.com", 30), 60)));
    }

    [Fact]
    public void LeavesUnreadableAnswersAlone()
    {
        var cut = Answer("example.com", 3600)[..^3];
        Assert.Equal(cut, Dns.CapTtls(cut, 60));
        Assert.Equal(new byte[5], Dns.CapTtls(new byte[5], 60));
    }

    [Fact]
    public void IgnoresResponsesAndMalformedQueries()
    {
        var response = Query("example.com");
        response[2] = 0x81;
        Assert.Null(Dns.ParseQuestion(response));
        var pointer = Query("example.com");
        pointer[12] = 0xc0;
        Assert.Null(Dns.ParseQuestion(pointer));
        Assert.Null(Dns.ParseQuestion(Query("example.com")[..^2]));
        Assert.Null(Dns.ParseQuestion(new byte[5]));
    }
}
