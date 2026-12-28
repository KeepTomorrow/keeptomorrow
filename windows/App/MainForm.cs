using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using System.Security.Principal;
using KeepTomorrow.Filter;
using KeepTomorrow.Lock;
using Microsoft.Win32;

namespace KeepTomorrow.App;

/// <summary>
/// The app window. Like the Android app, it picks a page from the lock's state: setup, protected,
/// unlock, and the one change an unlock allows. It talks to the service through the pipe, and to our
/// server only to report a wrongly blocked site.
/// </summary>
internal sealed class MainForm : Form
{
    private enum Step { Level, Mode, Pin, Email, Categories, Confirm }

    private const int WmActivateApp = 0x001C;

    private readonly ServiceClient service;
    private readonly Band band;
    private LockStatus status = new(false);
    private Page current = new(Strings.Get("app.name")); // Until the service answers.
    private string? unlockPin; // The trusted person's PIN, only while an unlocked page is open.
    private int visits; // Counts how often the user left the window.

    public MainForm(ServiceClient service)
    {
        this.service = service;
        Text = Strings.Get("app.name");
        Icon = new Icon(typeof(MainForm).Assembly.GetManifestResourceStream("KeepTomorrow.ico")!);
        if (Theme.Colored)
        {
            BackColor = Theme.Morning;
            ForeColor = Theme.Ink;
        }
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = LogicalToDeviceUnits(new Size(680, 680)); // Wide enough for the level comparison table and three buttons.
        MinimumSize = LogicalToDeviceUnits(new Size(500, 500));
        Controls.Add(current);
        band = new Band(ChooseLanguage);
        Controls.Add(band); // After the page, so it docks first and the page fills the rest.
        var clock = new System.Windows.Forms.Timer { Interval = 30_000, Enabled = true };
        clock.Tick += (_, _) => current.Tick?.Invoke();
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized) UserLeft();
        };
        SessionSwitchEventHandler locked = (_, e) =>
        {
            if (e.Reason == SessionSwitchReason.SessionLock) UserLeft();
        };
        SystemEvents.SessionSwitch += locked;
        Disposed += (_, _) =>
        {
            clock.Dispose();
            SystemEvents.SessionSwitch -= locked;
        };
        Shown += async (_, _) => await ShowState();
        Activated += async (_, _) => await service.SendAsync(new Request(Command.Refresh)); // Like Android on resume, not on a timer.
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.StyleTitleBar(Handle);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == WmActivateApp && m.WParam == 0) UserLeft(); // Another app's window took over. Our own dialogs don't count.
    }

    /// <summary>Leaving the window ends an unlock, like leaving the app does on Android.</summary>
    private void UserLeft()
    {
        visits++;
        if (current.Unlocked) Open(Home(null));
    }

    /// <summary>Asks the service for the state and shows the page that fits.</summary>
    private async Task ShowState(string? note = null)
    {
        var response = await Send(new Request(Command.Status));
        Open(response.Status is null ? NotRunning(Texts.ServiceError(response.Error)!) : status.Locked ? Home(note) : Welcome(note));
    }

    private async void ChooseLanguage()
    {
        if (LanguagePicker.ShowDialog(this) is not { } chosen || chosen == Strings.ResolveLanguage()) return;
        Strings.SetLanguage(chosen);
        Text = Strings.Get("app.name");
        band.Invalidate();
        await ShowState();
    }

    private Page NotRunning(string error)
    {
        var page = new Page(Strings.Get("not_running.title"));
        page.Paragraph(error);
        page.Button(Strings.Get("common.try_again"), async () => await ShowState(), main: true);
        return page;
    }

    private Page Welcome(string? note)
    {
        var page = new Page(Strings.Get("app.name"));
        if (note is not null) page.Paragraph(note);
        page.Paragraph(Strings.Get("welcome.intro"));
        page.Heading(Strings.Get("welcome.blocks_heading"));
        page.Paragraph(status.Available.Length > 0
            ? Strings.Format("welcome.blocks_body_extras", Texts.InSentence(status.Available))
            : Strings.Get("welcome.blocks_body"));
        page.Heading(Strings.Get("welcome.level_heading"));
        page.Paragraph(Strings.Get("welcome.level_body"));
        page.Paragraph(Strings.Get("welcome.level_free"));
        page.Heading(Strings.Get("welcome.private_heading"));
        page.Paragraph(Strings.Get("welcome.private_body"));
        var agree = page.Check(Strings.Get("welcome.agree"));
        var next = page.Button(Strings.Get("common.continue"), () => Open(ChooseLevel(new Setup(changing: false))), main: true);
        next.Enabled = false;
        agree.CheckedChanged += (_, _) => next.Enabled = agree.Checked;
        return page;
    }

    /// <summary>Choices on the way to locking, upgrading, or changing who can unlock it.</summary>
    private sealed class Setup(bool changing, bool upgrading = false)
    {
        public bool Changing { get; } = changing;
        public bool Upgrading { get; } = upgrading;
        public RestrictionLevel Level { get; set; } = RestrictionLevel.Strict;
        public UnlockMode? Mode { get; set; }
        public string? Pin { get; set; }
        public Contact? Contact { get; set; }
        public HashSet<Category> Categories { get; } = [];
    }

    /// <summary>The setup steps in order. Changing or upgrading a lock leaves its categories alone. A build without category lists skips them.</summary>
    private Page StepPage(Setup setup, Step from, int by)
    {
        var needsUnlock = Levels.RequiresUnlock(setup.Level);
        List<Step> steps =
        [
            .. setup.Changing ? [] : new[] { Step.Level },
            .. needsUnlock ? new[] { Step.Mode } : [],
            .. needsUnlock && setup.Mode == UnlockMode.TrustedPerson ? new[] { Step.Pin, Step.Email } : [],
            .. setup.Changing || setup.Upgrading || status.Available.Length == 0 ? [] : new[] { Step.Categories },
            Step.Confirm,
        ];
        return steps[steps.IndexOf(from) + by] switch
        {
            Step.Level => ChooseLevel(setup),
            Step.Mode => ChooseMode(setup),
            Step.Pin => ChoosePin(setup),
            Step.Email => ChooseEmail(setup),
            Step.Categories => ChooseCategories(setup),
            _ => ConfirmLock(setup),
        };
    }

    private Page ChooseLevel(Setup setup)
    {
        var min = setup.Upgrading ? (RestrictionLevel)((int)status.Level + 1) : RestrictionLevel.Light;
        if (setup.Level < min) setup.Level = min;
        var page = new Page(Strings.Get(setup.Upgrading ? "choose_level.title_upgrade" : "choose_level.title"));
        page.Paragraph(Strings.Get(setup.Upgrading ? "choose_level.body_upgrade" : "choose_level.body"));
        var picker = AddLevelPicker(page, setup.Level, min: min);
        picker.LevelChanged += level => setup.Level = level;
        page.Button(Strings.Get("common.continue"), () => Open(StepPage(setup, Step.Level, 1)), main: true);
        page.Button(Strings.Get("common.back"), () => Open(setup.Upgrading ? Home(null) : Welcome(null)));
        return page;
    }

    private Page ChooseMode(Setup setup)
    {
        var page = new Page(Strings.Get("choose_mode.title"), unlocked: setup.Changing);
        var next = page.Button(Strings.Get("common.continue"), () => Open(StepPage(setup, Step.Mode, 1)), main: true);
        next.Enabled = setup.Mode is not null;
        foreach (var (mode, title, text) in new[]
        {
            (UnlockMode.TrustedPerson, Strings.Get("choose_mode.trusted_title"),
                Strings.Format("choose_mode.trusted_body", Texts.DaysIn(Unlock.WaitingDays(UnlockMode.TrustedPerson)))),
            (UnlockMode.WaitingPeriod, Strings.Get("choose_mode.wait_title"),
                Strings.Format("choose_mode.wait_body", Texts.DaysIn(Unlock.WaitingDays(UnlockMode.WaitingPeriod)))),
        })
        {
            page.Choice(title, text, setup.Mode == mode, () =>
            {
                setup.Mode = mode;
                next.Enabled = true;
            });
        }
        if (setup.Changing) page.Button(Strings.Get("common.cancel"), () => Open(Home(null))); // Ends the unlock.
        else page.Button(Strings.Get("common.back"), () => Open(StepPage(setup, Step.Mode, -1)));
        return page;
    }

    private Page ChoosePin(Setup setup)
    {
        var page = new Page(Strings.Get("choose_pin.title"), unlocked: setup.Changing);
        page.Paragraph(Strings.Format("choose_pin.body", Pin.MinLength));
        var pin = page.PinField(Strings.Get("choose_pin.pin"));
        var again = page.PinField(Strings.Get("choose_pin.pin_again"));
        var error = page.Error();
        var save = page.Button(Strings.Get("choose_pin.save"), () =>
        {
            setup.Pin = pin.Text;
            Open(StepPage(setup, Step.Pin, 1));
        }, main: true);
        page.Button(Strings.Get("common.back"), () => Open(StepPage(setup, Step.Pin, -1)));
        void Check()
        {
            error.Text = pin.Text.Length > 0 && !Pin.IsValid(pin.Text) ? Strings.Format("choose_pin.min_digits", Pin.MinLength)
                : again.Text.Length > 0 && again.Text.Length >= pin.Text.Length && again.Text != pin.Text ? Strings.Get("choose_pin.mismatch")
                : "";
            save.Enabled = Pin.IsValid(pin.Text) && again.Text == pin.Text;
        }
        pin.TextChanged += (_, _) => Check();
        again.TextChanged += (_, _) => Check();
        Check();
        return page;
    }

    /// <summary>Optional: emails to the trusted person, through our server. Only with the user's explicit consent.</summary>
    private Page ChooseEmail(Setup setup)
    {
        var page = new Page(Strings.Get("choose_email.title"), unlocked: setup.Changing);
        page.Paragraph(Strings.Get("choose_email.body"));
        var email = page.TextField(Strings.Get("choose_email.email_label"), setup.Contact?.Email);
        var badEmail = page.Error();
        var name = page.TextField(Strings.Get("choose_email.name_label"), setup.Contact?.Name);
        var nameHint = page.Paragraph("");
        var agreed = page.Check(Strings.Get("choose_email.consent")); // Never ticked in advance.
        page.Paragraph(Strings.Get("choose_email.withdraw"));
        void Next(Contact? contact)
        {
            setup.Contact = contact;
            Open(StepPage(setup, Step.Email, 1));
        }
        var next = page.Button(Strings.Get("common.continue"), () => Next(Contact.Of(email.Text, name.Text, Strings.ResolveLanguage())), main: true);
        page.Button(Strings.Get("choose_email.skip"), () => Next(null));
        page.Button(Strings.Get("common.back"), () => Open(StepPage(setup, Step.Email, -1)));
        void Check()
        {
            badEmail.Text = email.Text.Trim().Length > 0 && Contact.ParseEmail(email.Text) is null ? Strings.Get("choose_email.bad_email") : "";
            var nameOk = Contact.IsName(name.Text);
            nameHint.Text = Strings.Get(nameOk ? "choose_email.name_hint" : "choose_email.name_invalid");
            nameHint.ForeColor = nameOk ? Color.Empty : Theme.Error; // Empty: the page's colour.
            next.Enabled = agreed.Checked && Contact.Of(email.Text, name.Text) is not null;
        }
        email.TextChanged += (_, _) => Check();
        name.TextChanged += (_, _) => Check();
        agreed.CheckedChanged += (_, _) => Check();
        Check();
        return page;
    }

    private Page ChooseCategories(Setup setup)
    {
        var page = new Page(Strings.Get("categories.title"));
        page.Paragraph(Strings.Get("categories.body"));
        foreach (var category in status.Available)
        {
            var box = page.Toggle(Texts.Title(category), Texts.Description(category), setup.Categories.Contains(category));
            box.CheckedChanged += (_, _) =>
            {
                if (box.Checked) setup.Categories.Add(category);
                else setup.Categories.Remove(category);
            };
        }
        page.Paragraph(Levels.RequiresUnlock(setup.Level)
            ? Strings.Format("categories.note_locked", Texts.ApprovalBy(setup.Mode!.Value))
            : Strings.Get("categories.note_light"));
        page.Button(Strings.Get("common.continue"), () => Open(StepPage(setup, Step.Categories, 1)), main: true);
        page.Button(Strings.Get("common.back"), () => Open(StepPage(setup, Step.Categories, -1)));
        return page;
    }

    private Page ConfirmLock(Setup setup)
    {
        var level = setup.Changing ? status.Level : setup.Level;
        var needsUnlock = Levels.RequiresUnlock(level);
        var mode = setup.Mode ?? UnlockMode.WaitingPeriod;
        IEnumerable<Category> extras = setup.Changing || setup.Upgrading ? status.On() : setup.Categories.Order();
        var page = new Page(Strings.Get(needsUnlock ? "confirm.title_lock" : "confirm.title_protect"), unlocked: setup.Changing);
        List<string> points =
        [
            Strings.Format("confirm.level", Texts.LevelTitle(level)),
            Strings.Get("confirm.gambling_blocked"),
        ];
        if (extras.Any()) points.Add(Strings.Format("confirm.also_blocked", string.Join(", ", extras.Select(c => Texts.Title(c)))));
        if (!setup.Changing)
        {
            if (Levels.LocksAdminAccount(level))
            {
                points.Add(Strings.Get("confirm.strict_account"));
                points.Add(Strings.Get("confirm.bypass_apps"));
            }
            else if (Levels.BlocksBypasses(level))
            {
                points.Add(Strings.Get("confirm.keep_admin"));
                points.Add(Strings.Get("confirm.bypass_apps"));
            }
            else
            {
                points.Add(Strings.Get("confirm.light_admin"));
            }
        }
        if (needsUnlock)
        {
            points.Add(Strings.Format("confirm.unlock_rule", Texts.ApprovalBy(mode)));
            if (mode == UnlockMode.TrustedPerson)
            {
                if (Levels.LocksAdminAccount(level)) points.Add(Strings.Get("confirm.recovery_code"));
                points.Add(setup.Contact is { } contact
                    ? Strings.Format("confirm.emails_on", contact.Email)
                    : Strings.Get("confirm.emails_off"));
            }
        }
        if (setup.Changing && status.Mode == UnlockMode.TrustedPerson && Levels.LocksAdminAccount(level))
            points.Add(Strings.Get("confirm.old_code_ends"));
        page.Bullets(points);
        var error = page.Error();
        var emails = needsUnlock && mode == UnlockMode.TrustedPerson ? setup.Contact : null;
        var actionText = !needsUnlock
            ? Strings.Get("confirm.action_light")
            : setup.Upgrading ? Strings.Format("confirm.action_upgrade", Texts.LevelTitle(level))
            : Strings.Get("confirm.action_lock");
        page.Button(actionText, async () =>
        {
            var req = needsUnlock
                ? new Request(Command.Lock, unlockPin, mode, setup.Pin, [.. setup.Categories], emails, level)
                : new Request(Command.Lock, Categories: [.. setup.Categories], Level: RestrictionLevel.Light);
            var response = await Send(req);
            if (!response.Ok) error.Text = Texts.ServiceError(response.Error);
            else if (response.RecoveryCode is { } code) Open(HandOver(code, setup.Changing));
            else Open(Locked(setup.Changing, level));
        }, filled: true); // Not on Enter: locking is a step to take on purpose.
        page.Button(Strings.Get("common.back"), () => Open(StepPage(setup, Step.Confirm, -1)));
        return page;
    }

    /// <summary>The recovery code is shown once, so the trusted person should be the one to see it.</summary>
    private Page HandOver(string code, bool changing)
    {
        var page = new Page(Strings.Get("handover.title"));
        page.Paragraph(Strings.Get("handover.body"));
        page.Button(Strings.Get("handover.show"), () => Open(RecoveryCode(code, changing)), main: true);
        return page;
    }

    private Page RecoveryCode(string code, bool changing)
    {
        var page = new Page(Strings.Get("recovery.title"));
        page.Code(code);
        page.Paragraph(Strings.Get("recovery.write_down"));
        page.Paragraph(Strings.Format("recovery.account_note", Protocol.AdminAccount));
        var written = page.Check(Strings.Get("recovery.confirm"));
        var done = page.Button(Strings.Get("common.done"), () => Open(Locked(changing, RestrictionLevel.Strict)), main: true);
        done.Enabled = false;
        written.CheckedChanged += (_, _) => done.Enabled = written.Checked;
        return page;
    }

    /// <summary>Strict locking takes the account's admin rights, but the open sign-in keeps them until it ends.</summary>
    private Page Locked(bool changing, RestrictionLevel level)
    {
        if (changing) return Home(Strings.Get("locked.note_again"));
        if (!Levels.LocksAdminAccount(level)) return Home(Strings.Format("locked.note_level_on", Texts.LevelTitle(level)));
        if (!SignInIsAdmin()) return Home(Strings.Get("locked.note_locked"));
        var page = new Page(Strings.Get("locked.title"));
        page.Paragraph(Strings.Get("locked.body_blocked"));
        page.Paragraph(Strings.Get("locked.body_signout"));
        page.Button(Strings.Get("common.sign_out_now"), SignOut, filled: true);
        page.Button(Strings.Get("common.later"), () => Open(Home(null)));
        return page;
    }

    /// <summary>Instant upgrade from Standard to Strict, keeping the existing unlock mode, PIN and trusted person.</summary>
    private Page UpgradeToStrict()
    {
        var page = new Page(Strings.Get("upgrade_strict.title"));
        page.Paragraph(Strings.Get("upgrade_strict.body"));
        AddLevelPicker(page, RestrictionLevel.Strict, min: RestrictionLevel.Strict);
        var error = page.Error();
        page.Button(Strings.Get("upgrade_strict.action"), async () =>
        {
            var response = await Send(new Request(Command.Lock, Level: RestrictionLevel.Strict));
            if (!response.Ok) error.Text = Texts.ServiceError(response.Error);
            else if (response.RecoveryCode is { } code) Open(HandOver(code, changing: false));
            else Open(Locked(changing: false, RestrictionLevel.Strict));
        }, filled: true);
        page.Button(Strings.Get("common.back"), () => Open(Home(null)));
        return page;
    }

    /// <summary>Downgrading to a lighter restriction level after an unlock has been approved.</summary>
    private Page DowngradeLevel()
    {
        var max = (RestrictionLevel)((int)status.Level - 1);
        var picked = max;
        var page = new Page(Strings.Get("downgrade.title"), unlocked: true);
        page.Paragraph(Strings.Get("downgrade.body"));
        var picker = AddLevelPicker(page, picked, max: max);
        var error = page.Error();
        var apply = page.Button(Strings.Format("downgrade.action", Texts.LevelTitle(picked)), async () =>
        {
            var leavingStrict = Levels.LocksAdminAccount(status.Level);
            var response = await Send(new Request(Command.Lock, unlockPin, Level: picked));
            if (!response.Ok)
            {
                error.Text = Texts.ServiceError(response.Error);
                return;
            }
            var note = leavingStrict
                ? Strings.Format("downgrade.note_signout", Texts.LevelTitle(picked))
                : Strings.Format("downgrade.note", Texts.LevelTitle(picked));
            Open(Home(note));
        }, main: true);
        picker.LevelChanged += level =>
        {
            picked = level;
            apply.Text = Strings.Format("downgrade.action", Texts.LevelTitle(level));
        };
        page.Button(Strings.Get("common.back"), () => Open(Unlocked()));
        return page;
    }

    /// <summary>What the user sees while protected: level, extra categories, upgrade path and ways out.</summary>
    private Page Home(string? note)
    {
        var level = status.Level;
        var needsUnlock = Levels.RequiresUnlock(level);
        var mode = status.Mode ?? UnlockMode.WaitingPeriod;
        var categories = status.Categories ?? [];
        List<string> problems = [];
        if (status.Missing is { Length: > 0 } missing)
        {
            problems.Add(Strings.Format("home.missing_item", string.Join(", ", missing.Select(m => Texts.MissingPart(m)))));
        }
        var signedInAsAdmin = Levels.LocksAdminAccount(level) && SignInIsAdmin();
        if (signedInAsAdmin) problems.Add(Strings.Get("home.admin_warning"));

        var page = new Page(Strings.Get(problems.Count == 0 ? "home.title_protected" : "home.title_partial"));
        if (note is not null) page.Paragraph(note);
        page.Paragraph(Strings.Format("home.status_line", Texts.LevelTitle(level)));
        if (status.LockedAt is { } lockedAt)
        {
            page.Paragraph(Texts.ProtectedSummary(lockedAt, DateTimeOffset.UtcNow));
        }
        if (problems.Count > 0)
        {
            page.Error().Text = Strings.Get("home.missing_header");
            page.Bullets(problems);
        }
        if (needsUnlock) TrustedPersonEmails(page);
        var offered = status.Available.Length > 0; // Builds from the public repo have no category lists.
        if (offered) page.Heading(Strings.Get("home.also_block"));
        var message = page.Error();
        foreach (var category in status.Available)
        {
            var box = page.Toggle(Texts.Title(category), Texts.Description(category), categories.Contains(category));
            box.AutoCheck = false;
            box.Click += async (_, _) =>
            {
                if (box.Checked)
                {
                    if (needsUnlock)
                    {
                        message.Text = Strings.Get("home.category_off_needs_unlock");
                        return;
                    }
                    var off = await Send(new Request(Command.SetCategories, Categories: [.. categories.Where(c => c != category)]));
                    if (off.Ok) Open(Home(null));
                    else message.Text = Texts.ServiceError(off.Error);
                    return;
                }
                if (needsUnlock && !Confirm(
                    Strings.Format("home.category_confirm_title", Texts.Title(category)),
                    Strings.Format("home.category_confirm_body", Texts.ApprovalBy(mode)),
                    Strings.Get("home.category_confirm_yes"))) return;
                var response = await Send(new Request(Command.SetCategories, Categories: [.. categories, category]));
                if (response.Ok) Open(Home(null));
                else message.Text = Texts.ServiceError(response.Error);
            };
        }
        if (needsUnlock)
        {
            page.Paragraph(Strings.Format(offered ? "home.note_locked_with_categories" : "home.note_locked", Texts.ApprovalBy(mode)));
        }
        else
        {
            page.Paragraph(Strings.Get("home.note_light"));
        }
        if (level == RestrictionLevel.Light)
        {
            page.ContentButton(Strings.Get("home.upgrade_level"), () => Open(ChooseLevel(new Setup(changing: false, upgrading: true) { Level = RestrictionLevel.Standard })));
            page.Button(Strings.Get("home.turn_off"), async () =>
            {
                if (!Confirm(Strings.Get("home.turn_off_title"), Strings.Get("home.turn_off_body"), Strings.Get("home.turn_off_yes"))) return;
                var response = await Send(new Request(Command.Remove));
                if (response.Ok) Open(Welcome(Strings.Get("home.protection_off")));
                else message.Text = Texts.ServiceError(response.Error);
            });
        }
        else
        {
            if (level == RestrictionLevel.Standard) page.ContentButton(Strings.Get("home.upgrade_strict"), () => Open(UpgradeToStrict()));
            page.Button(Strings.Get("home.unlock_options"), () => Open(UnlockOptions()));
        }
        var customCount = (status.CustomDomains ?? []).Length;
        page.ContentButton(
            customCount > 0 ? Strings.Format("home.custom_sites_count", customCount) : Strings.Get("home.custom_sites"),
            () => Open(CustomSites()));
        page.ContentButton(Strings.Get("home.help"), () => Open(HelpPage(() => Open(Home(null)))));
        page.Button(Strings.Get("home.report_site"), () => Open(Report()));
        if (signedInAsAdmin) page.Button(Strings.Get("common.sign_out_now"), SignOut, filled: true);
        return page;
    }

    /// <summary>Whether the trusted person gets lock emails, if the user chose to email them.</summary>
    private void TrustedPersonEmails(Page page)
    {
        if (status.Contact is not { Email: var email } || status.Trusted is not { } trusted) return;
        page.Heading(Strings.Get("trusted.heading"));
        page.Paragraph(trusted switch
        {
            Trusted.Sending => Strings.Format("trusted.sending", email),
            Trusted.Waiting => Strings.Format("trusted.waiting", email),
            Trusted.Confirmed => Strings.Format("trusted.confirmed", email),
            Trusted.Stopped => Strings.Format("trusted.stopped", email),
            Trusted.Limited => Strings.Get("trusted.limited"),
            _ => Strings.Format("trusted.not_sent", email),
        });
        if (trusted is Trusted.Waiting or Trusted.Stopped)
        {
            page.ContentButton(Strings.Get("trusted.resend"), async () => Open(Home(Texts.ServiceError((await Send(new Request(Command.ResendConfirmEmail))).Error))));
        }
        // Shows the server's next answer once the service has it.
        page.Tick = async () =>
        {
            if ((await service.SendAsync(new Request(Command.Status))).Status?.Trusted != trusted && current == page) await ShowState();
        };
    }

    /// <summary>Sends only the site's name, straight from the app.</summary>
    private Page Report()
    {
        var page = new Page(Strings.Get("report.title"));
        page.Paragraph(Strings.Get("report.body"));
        var site = page.TextField(Strings.Get("report.field"));
        page.Paragraph(Strings.Get("report.privacy"));
        var send = page.Button(Strings.Get("report.send"), async () =>
        {
            using var http = Server.Client();
            var sent = await Wait(() => Reports.SendAsync(http, Reports.DomainFrom(site.Text)!));
            Open(Home(Strings.Get(sent ? "report.sent" : "report.failed")));
        }, main: true);
        send.Enabled = false;
        site.TextChanged += (_, _) => send.Enabled = Reports.DomainFrom(site.Text) is not null;
        page.Button(Strings.Get("common.back"), () => Open(Home(null)));
        return page;
    }

    /// <summary>User-added custom blocked domains stored only on this PC.</summary>
    private Page CustomSites(string? note = null)
    {
        var needsUnlock = Levels.RequiresUnlock(status.Level);
        var currentDomains = status.CustomDomains ?? [];
        var page = new Page(Strings.Get("custom_sites.title"));
        if (note is not null) page.Paragraph(note);
        page.Paragraph(Strings.Get("custom_sites.intro"));
        var field = page.TextField(Strings.Get("custom_sites.field"));
        var error = page.Error();
        var add = page.ContentButton(Strings.Get("custom_sites.add"), async () =>
        {
            var domain = CustomDomains.Parse(field.Text);
            if (domain is null) return;
            if (currentDomains.Contains(domain, StringComparer.Ordinal))
            {
                error.Text = Strings.Format("custom_sites.duplicate", domain);
                return;
            }
            if (currentDomains.Length >= CustomDomains.MaxCount)
            {
                error.Text = Strings.Format("custom_sites.limit", CustomDomains.MaxCount);
                return;
            }
            var response = await Send(new Request(Command.SetCustomDomains, CustomDomains: [.. currentDomains, domain]));
            if (response.Ok) Open(CustomSites(Strings.Format("custom_sites.added", domain)));
            else error.Text = Texts.ServiceError(response.Error);
        }, main: true);
        add.Enabled = false;
        field.TextChanged += (_, _) =>
        {
            error.Text = "";
            add.Enabled = CustomDomains.Parse(field.Text) is not null;
        };
        page.Paragraph(Strings.Get(needsUnlock ? "custom_sites.note_locked" : "custom_sites.note_light"));
        if (currentDomains.Length == 0)
        {
            page.Paragraph(Strings.Get("custom_sites.empty"));
        }
        else
        {
            foreach (var domain in currentDomains)
            {
                page.ContentButton(Strings.Format("custom_sites.remove_item", domain), async () =>
                {
                    if (needsUnlock)
                    {
                        error.Text = Strings.Get("custom_sites.remove_locked");
                        return;
                    }
                    var remaining = currentDomains.Where(d => !d.Equals(domain, StringComparison.Ordinal)).ToArray();
                    var response = await Send(new Request(Command.SetCustomDomains, CustomDomains: remaining));
                    if (response.Ok) Open(CustomSites(Strings.Format("custom_sites.removed", domain)));
                    else error.Text = Texts.ServiceError(response.Error);
                });
            }
        }
        page.Button(Strings.Get("common.back"), () => Open(Home(null)));
        return page;
    }

    /// <summary>Free, independent gambling support resources for the active language.</summary>
    private Page HelpPage(Action onBack)
    {
        var lang = Strings.ResolveLanguage();
        var page = new Page(Strings.Get("help.title"));
        page.Paragraph(Strings.Get("help.intro"));
        foreach (var item in Helplines.ForLocale(lang))
        {
            page.ContentButton($"{item.Name} ({item.Host})", () => Helplines.OpenUrl(item.Url));
        }
        page.Paragraph(Strings.Get("help.self_exclusion_note"));
        page.ContentButton($"{Strings.Get("help.self_exclusion")} (keeptomorrow.app)", () => Helplines.OpenUrl(Helplines.GuideUrl(lang)));
        page.Paragraph(Strings.Get("help.privacy"));
        page.Button(Strings.Get("common.back"), onBack);
        return page;
    }

    private Page UnlockOptions(string? error = null) => status.Ready ? Unlocked() : UnlockPage(error);

    /// <summary>The ways out: the trusted person's PIN, and the waiting period.</summary>
    private Page UnlockPage(string? note)
    {
        var mode = status.Mode!.Value;
        var page = new Page(Strings.Get("unlock.title"));
        if (mode == UnlockMode.TrustedPerson)
        {
            page.Heading(Strings.Get("unlock.trusted_heading"));
            var field = page.PinField(Strings.Get("choose_pin.pin"));
            var error = page.Error();
            var unlock = page.ContentButton(Strings.Get("unlock.action"), async () =>
            {
                var pin = field.Text;
                field.Text = "";
                var visit = visits;
                var response = await Send(new Request(Command.Unlock, pin));
                if (response.Ok)
                {
                    if (visit != visits) return; // The window was left meanwhile, which ends the unlock.
                    unlockPin = pin;
                    Open(Unlocked());
                    return;
                }
                var localizedError = Texts.ServiceError(response.Error);
                error.Text = status.TryAgainAt is { } at && at > DateTimeOffset.UtcNow
                    ? Strings.Format("unlock.try_again_in", localizedError ?? "", Texts.Duration(at - DateTimeOffset.UtcNow))
                    : localizedError;
            }, main: true);
            unlock.Enabled = false;
            field.TextChanged += (_, _) => unlock.Enabled = field.Text.Length > 0;
            page.Heading(Strings.Get("unlock.cant_reach"));
        }
        if (status.ReadyAt is not { } readyAt)
        {
            page.Paragraph(Strings.Format("unlock.wait_intro", Texts.DaysIn(Unlock.WaitingDays(mode)), Texts.DaysFor(Unlock.OpenDays)));
            page.ContentButton(Strings.Get("unlock.ask"), async () => Open(UnlockPage(Texts.ServiceError((await Send(new Request(Command.RequestUnlock))).Error))));
        }
        else
        {
            var left = page.Paragraph("");
            void Show() => left.Text = DateTimeOffset.UtcNow < readyAt
                ? Strings.Format("unlock.requested_countdown", Texts.Duration(readyAt - DateTimeOffset.UtcNow), readyAt.ToLocalTime().ToString("f", CultureInfo.CurrentUICulture))
                : Strings.Get("unlock.requested_online");
            Show();
            page.Tick = async () =>
            {
                Show();
                if (DateTimeOffset.UtcNow < readyAt) return;
                var response = await Send(new Request(Command.Status)); // The service decides: it goes by our server's clock.
                if (current == page && (status.Ready || status.ReadyAt != readyAt)) Open(UnlockOptions(Texts.ServiceError(response.Error)));
            };
            page.ContentButton(Strings.Get("unlock.cancel_request"), async () => Open(UnlockPage(Texts.ServiceError((await Send(new Request(Command.CancelUnlock))).Error))));
        }
        if (note is not null) page.Error().Text = note;
        page.ContentButton(Strings.Get("unlock.help"), () => Open(HelpPage(() => Open(UnlockPage(null)))));
        page.Button(Strings.Get("common.back"), () => Open(Home(null)));
        return page;
    }

    /// <summary>The one change an unlock allows. It carries the trusted person's PIN, or none after the waiting period.</summary>
    private Page Unlocked()
    {
        var page = new Page(Strings.Get("unlocked.title"), unlocked: true);
        page.Paragraph(Strings.Get("unlocked.body"));
        var error = page.Error();
        if (status.On().Length > 0)
        {
            page.ContentButton(Strings.Get("unlocked.categories_off_action"), async () =>
            {
                var response = await Send(new Request(Command.SetCategories, unlockPin, Categories: []));
                if (response.Ok) Open(Home(Strings.Get("unlocked.categories_off_note")));
                else error.Text = Texts.ServiceError(response.Error);
            });
        }
        if (status.CustomDomains is { Length: > 0 })
        {
            page.ContentButton(Strings.Get("unlocked.clear_custom_sites"), async () =>
            {
                var response = await Send(new Request(Command.SetCustomDomains, unlockPin, CustomDomains: []));
                if (response.Ok) Open(Home(Strings.Get("unlocked.clear_custom_sites_done")));
                else error.Text = Texts.ServiceError(response.Error);
            });
        }
        page.ContentButton(Strings.Get("unlocked.change_level"), () => Open(DowngradeLevel()));
        page.ContentButton(Strings.Get("unlocked.change_mode"), () => Open(ChooseMode(new Setup(changing: true) { Level = status.Level, Contact = status.Contact })));
        page.ContentButton(Strings.Get("unlocked.remove_lock"), async () =>
        {
            var removeText = Strings.Get(Levels.LocksAdminAccount(status.Level) ? "unlocked.remove_body_strict" : "unlocked.remove_body_non_strict");
            if (!Confirm(Strings.Get("unlocked.remove_title"), removeText, Strings.Get("unlocked.remove_yes"))) return;
            if (current != page) return; // The window was left while asking, which ended the unlock.
            var response = await Send(new Request(Command.Remove, unlockPin));
            var doneText = Strings.Get(Levels.LocksAdminAccount(status.Level) ? "unlocked.removed_strict" : "unlocked.removed_non_strict");
            if (response.Ok) Open(Welcome(doneText));
            else error.Text = Texts.ServiceError(response.Error);
        });
        page.Button(Strings.Get("common.back"), () => Open(Home(null)));
        return page;
    }

    private static LevelPicker AddLevelPicker(Page page, RestrictionLevel initial,
        RestrictionLevel min = RestrictionLevel.Light, RestrictionLevel max = RestrictionLevel.Strict)
    {
        var picker = new LevelPicker(initial, min, max);
        return page.FullWidth(picker, picker.ResizeTo);
    }

    private void Open(Page next)
    {
        if (!next.Unlocked) unlockPin = null; // Ends the unlock.
        var old = current;
        current = next;
        Controls.Add(next);
        next.BringToFront(); // Docks after the band.
        // Focus moves before the old page goes, or Windows would pick a control itself, and picking a
        // radio button checks it. Only a text field gets it, so a held Enter key can't press anything else.
        ActiveControl = next.FirstField;
        AcceptButton = next.Main;
        Controls.Remove(old);
        BeginInvoke(new Action(old.Dispose)); // Not right away: one of its buttons may still be handling a click.
    }

    /// <summary>Sends one request to the service while the page waits.</summary>
    private async Task<Response> Send(Request request)
    {
        var response = await Wait(() => service.SendAsync(request));
        if (response.Status is { } now) status = now;
        return response;
    }

    /// <summary>Runs <paramref name="work"/> while the page waits, so nothing is sent twice.</summary>
    private async Task<T> Wait<T>(Func<Task<T>> work)
    {
        var waiting = current;
        waiting.Enabled = false;
        UseWaitCursor = true;
        var result = await work();
        UseWaitCursor = false;
        waiting.Enabled = true;
        return result;
    }

    /// <summary>Asks before a step that's hard to undo.</summary>
    private bool Confirm(string heading, string text, string yes)
    {
        var agree = new TaskDialogButton(yes);
        var question = new TaskDialogPage { Caption = Strings.Get("app.name"), Heading = heading, Text = text, Buttons = { agree, TaskDialogButton.Cancel } };
        return TaskDialog.ShowDialog(this, question) == agree;
    }

    /// <summary>True while this sign-in still holds admin rights, used or not (with UAC they're held back until needed).</summary>
    private static bool SignInIsAdmin()
    {
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value;
        using var me = WindowsIdentity.GetCurrent();
        return me.Claims.Any(claim => claim.Value == admins && claim.Type is ClaimTypes.GroupSid or ClaimTypes.DenyOnlySid);
    }

    private static void SignOut()
    {
        using var signOut = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/l") { CreateNoWindow = true });
    }
}
