namespace KeepTomorrow.Tests;

public class ReportsTests
{
    [Theory]
    [InlineData("example.org", "example.org")]
    [InlineData("  WWW.Example.org. ", "www.example.org")]
    [InlineData("https://shop.example.org/a/b?c=d#e", "shop.example.org")]
    [InlineData("http://user@example.org:8080/", "example.org")]
    [InlineData("Look: https://example.org/x", "example.org")]
    [InlineData("<https://example.org/x>", "example.org")]
    [InlineData("(https://example.org/x)", "example.org")]
    [InlineData("\"https://example.org/x\"", "example.org")]
    public void FindsTheDomainInWhatWasTyped(string input, string domain) => Assert.Equal(domain, Reports.DomainFrom(input));

    [Theory]
    [InlineData("example.org/login?next=https://example.com")]
    [InlineData("https://example.org/?next=https://example.com")]
    public void IgnoresLinksInsideTheLink(string input) => Assert.Equal("example.org", Reports.DomainFrom(input));

    [Theory]
    [InlineData("")]
    [InlineData("example")]
    [InlineData("not a site.com")]
    [InlineData("ex\"ample.org")]
    public void RejectsWhatIsNoDomain(string input) => Assert.Null(Reports.DomainFrom(input));

    [Fact]
    public async Task SendsOnlyTheDomain()
    {
        var server = new FakeServer(_ => (200, """{"ok":true}"""));
        Assert.True(await Reports.SendAsync(server.Client(), "example.org"));
        var asked = Assert.Single(server.Requests);
        Assert.Equal("POST /api/report", asked.ToString());
        Assert.Equal("KeepTomorrow", asked.UserAgent);
        Assert.Null(asked.Authorization);
        Assert.Equal("""{"domain":"example.org"}""", asked.Body);
    }

    [Fact]
    public async Task SaysWhenAReportDidNotArrive()
    {
        Assert.False(await Reports.SendAsync(new FakeServer(_ => (400, """{"error":"invalid domain"}""")).Client(), "1.2.3.4"));
        Assert.False(await Reports.SendAsync(new FakeServer(_ => (200, "")) { Online = false }.Client(), "example.org"));
    }
}
