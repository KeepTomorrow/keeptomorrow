using KeepTomorrow.Service;

namespace KeepTomorrow.Tests;

/// <summary>Checks the always-on lists put in place by scripts/update-lists.sh.</summary>
public class BundledListTests
{
    private static readonly Blocklist List =
        Blocklist.FromFiles(Blocklist.FilesIn(Path.Combine(AppContext.BaseDirectory, "lists", "blocklist")));

    [Theory]
    [InlineData("csgoroll.com")]
    [InlineData("clash.gg")]
    [InlineData("hellcase.com")]
    [InlineData("key-drop.com")]
    [InlineData("rustclash.com")]
    [InlineData("bandit.camp")]
    public void BlocksCaseBattleAndSkinSites(string site) => Assert.True(List.IsBlocked("www." + site));

    [Theory]
    [InlineData("chrome.cloudflare-dns.com")]
    [InlineData("dns.google")]
    [InlineData("dns.nextdns.io")]
    public void BlocksEncryptedDnsThatCouldSkipTheFilter(string host) => Assert.True(List.IsBlocked(host));

    [Theory]
    [InlineData("google.com")]
    [InlineData("microsoft.com")]
    [InlineData("windowsupdate.com")]
    [InlineData("youtube.com")]
    [InlineData("steampowered.com")]
    [InlineData("steamcommunity.com")]
    [InlineData("discord.com")]
    [InlineData("twitch.tv")]
    [InlineData("paypal.com")]
    [InlineData("wikipedia.org")]
    [InlineData("whatsapp.com")]
    [InlineData("web.whatsapp.com")]
    [InlineData("whatsapp.net")]
    [InlineData("g.whatsapp.net")]
    [InlineData("wa.me")]
    [InlineData("signal.org")]
    [InlineData("telegram.org")]
    [InlineData("mitid.dk")]
    [InlineData("mobilepay.dk")]
    [InlineData("danskebank.dk")]
    [InlineData("sparkasse.de")]
    [InlineData("dkb.de")]
    [InlineData("ing.de")]
    [InlineData("ausweisapp.bund.de")]
    [InlineData("revolut.com")]
    [InlineData("monzo.com")]
    [InlineData("chase.com")]
    public void LeavesEverydaySitesAlone(string site) => Assert.False(List.IsBlocked(site));

#if PRIVATE_LISTS
    private const string? WithoutOwnLists = null;
#else
    private const string WithoutOwnLists = "Needs our own lists from lists/private, which isn't public.";
#endif

    [Fact(Skip = WithoutOwnLists)]
    public void EveryCategoryHasItsOwnList()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "lists", "categories");
        foreach (var category in Enum.GetValues<Category>())
        {
            var files = Blocklist.FilesIn(folder).Where(path => Path.GetFileNameWithoutExtension(path) == category.ToString().ToLowerInvariant());
            Assert.True(Blocklist.FromFiles(files).Count > 0, $"No list for {category}");
        }
    }

    [Fact]
    public void OffersTheCategoriesOnlyWithOurOwnLists()
    {
        var available = new Lists(Path.Combine(Path.GetTempPath(), "KeepTomorrowTest-" + Guid.NewGuid()), new HttpClient()).Available();
#if PRIVATE_LISTS
        Assert.Equal(Enum.GetValues<Category>(), available); // Our releases, as before.
#else
        Assert.Empty(available);
#endif
    }
}
