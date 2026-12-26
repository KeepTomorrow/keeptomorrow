extern alias AppAssembly;

using System.Globalization;
using System.Text.Json;
using KeepTomorrow.Service;
using Microsoft.Extensions.Logging.Abstractions;
using AppHelplines = AppAssembly::KeepTomorrow.App.Helplines;
using AppStrings = AppAssembly::KeepTomorrow.App.Strings;
using AppTexts = AppAssembly::KeepTomorrow.App.Texts;

namespace KeepTomorrow.Tests;

public sealed class CustomDomainsTests : IDisposable
{
    private const string UserSid = "S-1-5-21-2000";
    private readonly string folder = Path.Combine(Path.GetTempPath(), "kt-custom-" + Guid.NewGuid());
    private readonly LockStore store;
    private readonly WindowsLock lockService;
    private readonly List<string[]> observedCustom = [];

    public CustomDomainsTests()
    {
        store = new LockStore(folder, protectFolder: false);
        var http = new HttpClient();
        var alerts = new Alerts(store, new Api(http));
        var lists = new Lists(folder, http);
        var host = new WindowsLock.HostOps(
            OtherAdmins: _ => [],
            IsAdmin: _ => true,
            SetAdmin: (_, _) => { },
            CreateAdmin: _ => { },
            DeleteAdmin: () => { },
            ArmSafetyNet: (_, _) => { },
            DisarmSafetyNet: () => { },
            MissingProtection: _ => []);
        lockService = new WindowsLock(store, alerts, lists, new ServerClock(), NullLogger<WindowsLock>.Instance, host);
        lockService.WatchFilter((_, domains) => observedCustom.Add([.. domains]));
    }

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void ParsesDomainsAndRejectsKeepTomorrow()
    {
        Assert.Equal("mirror-site.example", CustomDomains.Parse("mirror-site.example"));
        Assert.Equal("www.mirror-site.example", CustomDomains.Parse("  https://WWW.Mirror-Site.Example/play?x=1 "));
        Assert.Null(CustomDomains.Parse(""));
        Assert.Null(CustomDomains.Parse("localhost"));
        Assert.Null(CustomDomains.Parse("keeptomorrow.app"));
        Assert.Null(CustomDomains.Parse("https://api.keeptomorrow.app/v1"));
        Assert.Equal("notkeeptomorrow.app", CustomDomains.Parse("notkeeptomorrow.app"));
    }

    [Fact]
    public void AddingCustomDomainsWorksImmediatelyAndRemovalNeedsUnlockAtStandard()
    {
        var locked = lockService.Handle(
            new Request(Command.Lock, Mode: UnlockMode.TrustedPerson, NewPin: "4821", Level: RestrictionLevel.Standard),
            UserSid);
        Assert.True(locked.Ok);
        var originalLockedAt = locked.Status!.LockedAt;
        Assert.NotNull(originalLockedAt);

        // Adding custom sites works without PIN.
        var added = lockService.Handle(
            new Request(Command.SetCustomDomains, CustomDomains: ["https://Mirror-One.Example/play", "mirror-two.example"]),
            UserSid);
        Assert.True(added.Ok);
        Assert.Equal(["mirror-one.example", "mirror-two.example"], added.Status!.CustomDomains!);
        Assert.Equal(["mirror-one.example", "mirror-two.example"], observedCustom[^1]);

        // Removing any existing custom site without PIN is refused under Standard.
        var sneakRemove = lockService.Handle(
            new Request(Command.SetCustomDomains, CustomDomains: ["mirror-one.example"]),
            UserSid);
        Assert.False(sneakRemove.Ok);
        Assert.Equal(["mirror-one.example", "mirror-two.example"], store.Load()!.CustomDomains);

        // Pure upgrade to Strict preserves LockedAt and CustomDomains.
        var upgraded = lockService.Handle(new Request(Command.Lock, Level: RestrictionLevel.Strict), UserSid);
        Assert.True(upgraded.Ok);
        Assert.Equal(originalLockedAt, upgraded.Status!.LockedAt);
        Assert.Equal(["mirror-one.example", "mirror-two.example"], upgraded.Status.CustomDomains!);

        // Clearing custom domains with PIN succeeds and notifies filter.
        var cleared = lockService.Handle(new Request(Command.SetCustomDomains, Pin: "4821", CustomDomains: []), UserSid);
        Assert.True(cleared.Ok);
        Assert.Empty(cleared.Status!.CustomDomains!);
        Assert.Empty(observedCustom[^1]);
    }

    [Fact]
    public void LightLevelAllowsRemovingCustomDomainsAndPreservesLockedAtOnUpgrade()
    {
        var locked = lockService.Handle(new Request(Command.Lock, Level: RestrictionLevel.Light), UserSid);
        Assert.True(locked.Ok);
        var originalLockedAt = locked.Status!.LockedAt;
        Assert.NotNull(originalLockedAt);

        Assert.True(lockService.Handle(new Request(Command.SetCustomDomains, CustomDomains: ["a.example", "b.example"]), UserSid).Ok);
        var removedOne = lockService.Handle(new Request(Command.SetCustomDomains, CustomDomains: ["a.example"]), UserSid);
        Assert.True(removedOne.Ok);
        Assert.Equal(["a.example"], removedOne.Status!.CustomDomains!);

        // Upgrading Light -> Standard preserves LockedAt and remaining custom sites.
        var upgraded = lockService.Handle(
            new Request(Command.Lock, Mode: UnlockMode.WaitingPeriod, Level: RestrictionLevel.Standard),
            UserSid);
        Assert.True(upgraded.Ok);
        Assert.Equal(originalLockedAt, upgraded.Status!.LockedAt);
        Assert.Equal(["a.example"], upgraded.Status.CustomDomains!);
    }

    [Fact]
    public void RejectsMoreThanMaxCustomDomains()
    {
        Assert.True(lockService.Handle(new Request(Command.Lock, Level: RestrictionLevel.Light), UserSid).Ok);
        var tooMany = Enumerable.Range(0, CustomDomains.MaxCount + 1).Select(i => $"site{i}.example").ToArray();
        var rejected = lockService.Handle(new Request(Command.SetCustomDomains, CustomDomains: tooMany), UserSid);
        Assert.False(rejected.Ok);
        Assert.Equal("Too many custom sites.", rejected.Error);
    }

    [Fact]
    public void BlocklistIncludesExtraCustomDomainsWithoutAffectingEverydaySites()
    {
        var file = Path.Combine(folder, "base.txt");
        Directory.CreateDirectory(folder);
        File.WriteAllText(file, "base-gamble.example\n");
        var list = Blocklist.FromFiles([file], ["custom-mirror.example"]);
        Assert.True(list.IsBlocked("base-gamble.example"));
        Assert.True(list.IsBlocked("custom-mirror.example"));
        Assert.True(list.IsBlocked("m.custom-mirror.example"));
        Assert.False(list.IsBlocked("whatsapp.com"));
    }

    [Fact]
    public void OlderLockStateJsonDeserializesWithNullLockedAtAndEmptyCustomDomains()
    {
        var legacy = JsonSerializer.Deserialize<LockState>("""{"mode":"WaitingPeriod"}""", Protocol.Json)!;
        Assert.Null(legacy.LockedAt);
        Assert.Empty(legacy.CustomDomains);
    }

    [Fact]
    public void ProtectedSummaryFormatsTodayAndPluralDays()
    {
        var start = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var en = CultureInfo.GetCultureInfo("en-US");
        var today = AppTexts.ProtectedSummary(start, start.AddHours(6), en);
        Assert.Contains("Protected since today", today);
        var oneDay = AppTexts.ProtectedSummary(start, start.AddDays(1), en);
        Assert.Contains("Protected for 1 day", oneDay);
        var fiveDays = AppTexts.ProtectedSummary(start, start.AddDays(5), en);
        Assert.Contains("Protected for 5 days", fiveDays);
    }

    [Fact]
    public void HelplinesHaveValidHttpsUrlsForAllLocales()
    {
        foreach (var lang in AppStrings.Locales)
        {
            var items = AppHelplines.ForLocale(lang);
            Assert.NotEmpty(items);
            foreach (var item in items)
            {
                Assert.StartsWith("https://", item.Url, StringComparison.Ordinal);
                Assert.DoesNotContain('\u2014', item.Name);
            }
            var guide = AppHelplines.GuideUrl(lang);
            Assert.StartsWith("https://keeptomorrow.app/", guide, StringComparison.Ordinal);
        }
        Assert.Equal("https://keeptomorrow.app/block-gambling-sites", AppHelplines.GuideUrl("en"));
        Assert.Equal("https://keeptomorrow.app/de/block-gambling-sites", AppHelplines.GuideUrl("de"));
    }
}
