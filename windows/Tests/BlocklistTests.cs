using System.Buffers.Binary;

namespace KeepTomorrow.Tests;

public class BlocklistTests
{
    private readonly Blocklist list = Blocklist.Parse(
    [
        "# comment",
        "csgoroll.com",
        "0.0.0.0 rustclash.com",
        "||key-drop.com^",
        "*.bandit.camp",
        "127.0.0.1 localhost",
        "",
    ]);

    [Fact]
    public void ReadsAllFormatsAndSkipsNoise() => Assert.Equal(4, list.Count);

    [Fact]
    public void BlocksListedDomainsAndSubdomains()
    {
        Assert.True(list.IsBlocked("csgoroll.com"));
        Assert.True(list.IsBlocked("www.csgoroll.com"));
        Assert.True(list.IsBlocked("api.eu.rustclash.com"));
        Assert.True(list.IsBlocked("key-drop.com"));
        Assert.True(list.IsBlocked("bandit.camp"));
    }

    [Fact]
    public void IgnoresCaseAndTrailingDot() => Assert.True(list.IsBlocked("WWW.CSGOROLL.COM."));

    [Fact]
    public void DoesNotBlockParentsOrLookalikes()
    {
        Assert.False(list.IsBlocked("com"));
        Assert.False(list.IsBlocked("notcsgoroll.com"));
        Assert.False(list.IsBlocked("csgoroll.com.example.org"));
        Assert.False(list.IsBlocked("example.com"));
    }

    [Fact]
    public void RejectsInvalidNames()
    {
        Assert.Null(Blocklist.Normalize("localhost"));
        Assert.Null(Blocklist.Normalize("bad domain.com"));
        Assert.Null(Blocklist.Normalize(""));
    }

    [Fact]
    public void HashesMatchTheAndroidApp() =>
        Assert.Equal(0xee7160631269bf51UL, Blocklist.Hash("example.org")); // Same check in Blocklist.kt and hash_lists.py

    [Fact]
    public void ReadsHashFiles()
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, Blocklist.Hash("example.org"));
        var hashed = new Blocklist.Builder().AddHashes(bytes).Build();
        Assert.True(hashed.IsBlocked("www.example.org"));
        Assert.False(hashed.IsBlocked("example.com"));
    }
}
