using KeepTomorrow.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace KeepTomorrow.Tests;

/// <summary>Tests WindowsLock restriction-level transitions in a temp folder without touching real accounts.</summary>
public sealed class WindowsLockTests : IDisposable
{
    private const string UserSid = "S-1-5-21-1000";
    private readonly string folder = Path.Combine(Path.GetTempPath(), "kt-lock-" + Guid.NewGuid());
    private readonly LockStore store;
    private readonly Alerts alerts;
    private readonly WindowsLock lockService;
    private bool userIsAdmin = true;
    private bool failNextDemote;
    private string? adminPassword;
    private int? safetyNetDays;
    private List<string> otherAdmins = [];
    private readonly List<RestrictionLevel> levelEvents = [];

    public WindowsLockTests()
    {
        store = new LockStore(folder, protectFolder: false);
        var http = new HttpClient();
        alerts = new Alerts(store, new Api(http));
        var lists = new Lists(folder, http);
        var host = new WindowsLock.HostOps(
            OtherAdmins: _ => otherAdmins,
            IsAdmin: _ => userIsAdmin,
            SetAdmin: (_, admin) =>
            {
                if (!admin && failNextDemote) throw new InvalidOperationException("simulated failure");
                userIsAdmin = admin;
            },
            CreateAdmin: pwd => adminPassword = pwd,
            DeleteAdmin: () => adminPassword = null,
            ArmSafetyNet: (_, days) => safetyNetDays = days,
            DisarmSafetyNet: () => safetyNetDays = null,
            MissingProtection: _ => []);
        lockService = new WindowsLock(store, alerts, lists, new ServerClock(), NullLogger<WindowsLock>.Instance, host);
        lockService.LevelChanged += levelEvents.Add;
    }

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void LightLevelKeepsAdminAllowsFreeCategoryToggleAndRemovesWithoutUnlock()
    {
        var locked = lockService.Handle(new Request(Command.Lock, Categories: [Category.Crypto], Level: RestrictionLevel.Light), UserSid);
        Assert.True(locked.Ok);
        Assert.Null(locked.RecoveryCode);
        Assert.Equal(RestrictionLevel.Light, locked.Status!.Level);
        Assert.True(userIsAdmin);
        Assert.Null(adminPassword);
        Assert.Null(safetyNetDays);
        Assert.Null(alerts.Status());

        // Categories toggle off without unlock at Light level.
        var off = lockService.Handle(new Request(Command.SetCategories, Categories: []), UserSid);
        Assert.True(off.Ok);
        Assert.Empty(off.Status!.Categories!);

        // Removal works without unlock at Light level.
        var removed = lockService.Handle(new Request(Command.Remove), UserSid);
        Assert.True(removed.Ok);
        Assert.False(removed.Status!.Locked);
        Assert.True(userIsAdmin);
    }

    [Fact]
    public void StandardLevelEnforcesPinAndAlertsWhileKeepingAdmin()
    {
        var contact = Contact.Of("sam@example.com", "Sam");
        var locked = lockService.Handle(new Request(Command.Lock, Mode: UnlockMode.TrustedPerson, NewPin: "4821",
            Categories: [Category.Skins], Contact: contact, Level: RestrictionLevel.Standard), UserSid);
        Assert.True(locked.Ok);
        Assert.Null(locked.RecoveryCode);
        Assert.Equal(RestrictionLevel.Standard, locked.Status!.Level);
        Assert.True(userIsAdmin);
        Assert.Null(adminPassword);
        Assert.Null(safetyNetDays);
        Assert.Equal("sam@example.com", alerts.Status()?.Contact.Email);

        // Removing or turning off categories without PIN is refused.
        Assert.False(lockService.Handle(new Request(Command.SetCategories, Categories: []), UserSid).Ok);
        Assert.False(lockService.Handle(new Request(Command.Remove), UserSid).Ok);
    }

    [Fact]
    public void UpgradingLightToStandardToStrictNeedsNoUnlockAndPreservesSettings()
    {
        var contact = Contact.Of("sam@example.com", "Sam");
        Assert.True(lockService.Handle(new Request(Command.Lock, Categories: [Category.Crypto], Level: RestrictionLevel.Light), UserSid).Ok);

        // Upgrade Light -> Standard (sets unlock mode, keeps Crypto).
        var std = lockService.Handle(new Request(Command.Lock, Mode: UnlockMode.TrustedPerson, NewPin: "4821",
            Contact: contact, Level: RestrictionLevel.Standard), UserSid);
        Assert.True(std.Ok);
        Assert.Equal(RestrictionLevel.Standard, std.Status!.Level);
        Assert.Equal([Category.Crypto], std.Status.Categories);
        Assert.True(userIsAdmin);

        // Attempting to weaken UnlockMode during upgrade without PIN is refused.
        var sneak = lockService.Handle(new Request(Command.Lock, Mode: UnlockMode.WaitingPeriod, Level: RestrictionLevel.Strict), UserSid);
        Assert.False(sneak.Ok);
        Assert.Equal(RestrictionLevel.Standard, sneak.Status!.Level);

        // Pure upgrade Standard -> Strict needs NO PIN, keeps PIN + Contact + Categories, demotes admin and issues recovery code.
        var strict = lockService.Handle(new Request(Command.Lock, Level: RestrictionLevel.Strict), UserSid);
        Assert.True(strict.Ok);
        Assert.NotNull(strict.RecoveryCode);
        Assert.Equal(RestrictionLevel.Strict, strict.Status!.Level);
        Assert.Equal(UnlockMode.TrustedPerson, strict.Status.Mode);
        Assert.Equal([Category.Crypto], strict.Status.Categories);
        Assert.Equal("sam@example.com", alerts.Status()?.Contact.Email);
        Assert.False(userIsAdmin);
        Assert.Equal(strict.RecoveryCode, adminPassword);
        Assert.Equal(30, safetyNetDays);

        // Original PIN still unlocks after upgrade.
        Assert.True(lockService.Handle(new Request(Command.Unlock, Pin: "4821"), UserSid).Ok);
        Assert.Equal([RestrictionLevel.Light, RestrictionLevel.Standard, RestrictionLevel.Strict], levelEvents);
    }

    [Fact]
    public void DowngradingStrictToStandardToLightRequiresPinAndRestoresAdmin()
    {
        var contact = Contact.Of("sam@example.com", "Sam");
        var locked = lockService.Handle(new Request(Command.Lock, Mode: UnlockMode.TrustedPerson, NewPin: "4821",
            Categories: [Category.Trading], Contact: contact, Level: RestrictionLevel.Strict), UserSid);
        Assert.True(locked.Ok);
        Assert.False(userIsAdmin);

        // Downgrading without PIN is refused.
        Assert.False(lockService.Handle(new Request(Command.Lock, Level: RestrictionLevel.Standard), UserSid).Ok);
        Assert.False(lockService.Handle(new Request(Command.Lock, Level: RestrictionLevel.Light), UserSid).Ok);

        // Downgrade Strict -> Standard with PIN: restores admin, deletes KeepTomorrowAdmin, disarms safety net, keeps lock + contact.
        var std = lockService.Handle(new Request(Command.Lock, Pin: "4821", Level: RestrictionLevel.Standard), UserSid);
        Assert.True(std.Ok);
        Assert.Null(std.RecoveryCode);
        Assert.Equal(RestrictionLevel.Standard, std.Status!.Level);
        Assert.True(userIsAdmin);
        Assert.Null(adminPassword);
        Assert.Null(safetyNetDays);
        Assert.Equal([Category.Trading], std.Status.Categories);
        Assert.Equal("sam@example.com", alerts.Status()?.Contact.Email);

        // Downgrade Standard -> Light with PIN: ends alerts, keeps category, unlocks free changes.
        var light = lockService.Handle(new Request(Command.Lock, Pin: "4821", Level: RestrictionLevel.Light), UserSid);
        Assert.True(light.Ok);
        Assert.Equal(RestrictionLevel.Light, light.Status!.Level);
        Assert.Equal([Category.Trading], light.Status.Categories);
        Assert.Null(alerts.Status());
        Assert.True(lockService.Handle(new Request(Command.Remove), UserSid).Ok);
    }

    [Fact]
    public void FailedUpgradeToStrictRollsBackCleanlyToStandard()
    {
        Assert.True(lockService.Handle(new Request(Command.Lock, Mode: UnlockMode.WaitingPeriod, Level: RestrictionLevel.Standard), UserSid).Ok);
        otherAdmins = ["OtherAdmin"];
        var blocked = lockService.Handle(new Request(Command.Lock, Level: RestrictionLevel.Strict), UserSid);
        Assert.False(blocked.Ok);
        Assert.Equal(RestrictionLevel.Standard, store.Load()!.Level);

        otherAdmins = [];
        failNextDemote = true;
        Assert.Throws<InvalidOperationException>(() => lockService.Handle(new Request(Command.Lock, Level: RestrictionLevel.Strict), UserSid));
        Assert.True(userIsAdmin);
        Assert.Null(adminPassword);
        Assert.Null(safetyNetDays);
        Assert.Equal(RestrictionLevel.Standard, store.Load()!.Level);
    }
}
