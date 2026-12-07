using System.Diagnostics;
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
    private LockStatus status = new(false);
    private Page current = new("KeepTomorrow"); // Until the service answers.
    private string? unlockPin; // The trusted person's PIN, only while an unlocked page is open.
    private int visits; // Counts how often the user left the window.

    public MainForm(ServiceClient service)
    {
        this.service = service;
        Text = "KeepTomorrow";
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
        Controls.Add(new Band()); // After the page, so it docks first and the page fills the rest.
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
        Open(response.Status is null ? NotRunning(response.Error!) : status.Locked ? Home(note) : Welcome(note));
    }

    private Page NotRunning(string error)
    {
        var page = new Page("KeepTomorrow isn't answering");
        page.Paragraph(error);
        page.Button("Try again", async () => await ShowState(), main: true);
        return page;
    }

    private Page Welcome(string? note)
    {
        var page = new Page("KeepTomorrow");
        if (note is not null) page.Paragraph(note);
        page.Paragraph("A free self-exclusion tool for gambling. It blocks gambling sites on this PC, in every browser and app.");
        page.Heading("What it blocks");
        var extras = status.Available.Length > 0 ? $" If you like, also {Texts.InSentence(status.Available)}." : "";
        page.Paragraph("Casinos, betting, lotteries, and case-opening and skin-gambling sites." + extras);
        page.Heading("Choose your level of restriction");
        page.Paragraph("Pick Light for a simple filter you can turn off anytime, Standard for an unlock barrier while keeping admin rights, or Strict for a full lock that turns your account into a standard user.");
        page.Paragraph("Every level is free. You can upgrade to a stricter level anytime; downgrading requires your unlock.");
        page.Heading("Private");
        page.Paragraph("The filter runs on this PC. What you look up is never sent to us.");
        var agree = page.Check("This is my own PC, and I understand how KeepTomorrow works.");
        var next = page.Button("Continue", () => Open(ChooseLevel(new Setup(changing: false))), main: true);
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
        var page = new Page(setup.Upgrading ? "Upgrade restriction level" : "Choose your restriction level");
        page.Paragraph(setup.Upgrading
            ? "You can always move to a stricter level right away. Downgrading later requires an unlock."
            : "Slide or click a column to compare levels. Every level is free. You can always upgrade later; downgrading requires an unlock.");
        var picker = AddLevelPicker(page, setup.Level, min: min);
        picker.LevelChanged += level => setup.Level = level;
        page.Button("Continue", () => Open(StepPage(setup, Step.Level, 1)), main: true);
        page.Button("Back", () => Open(setup.Upgrading ? Home(null) : Welcome(null)));
        return page;
    }

    private Page ChooseMode(Setup setup)
    {
        var page = new Page("Who can unlock it?", unlocked: setup.Changing);
        var next = page.Button("Continue", () => Open(StepPage(setup, Step.Mode, 1)), main: true);
        next.Enabled = setup.Mode is not null;
        foreach (var (mode, title, text) in new[]
        {
            (UnlockMode.TrustedPerson, "A trusted person",
                "Someone you trust chooses a PIN, and only they can unlock it. If you can't reach them, " +
                $"you can still ask for an unlock, which opens after {Unlock.WaitingDays(UnlockMode.TrustedPerson)} days."),
            (UnlockMode.WaitingPeriod, "A waiting period",
                "No one else is involved. You can ask for an unlock at any time, " +
                $"and it opens after {Unlock.WaitingDays(UnlockMode.WaitingPeriod)} days."),
        })
        {
            page.Choice(title, text, setup.Mode == mode, () =>
            {
                setup.Mode = mode;
                next.Enabled = true;
            });
        }
        if (setup.Changing) page.Button("Cancel", () => Open(Home(null))); // Ends the unlock.
        else page.Button("Back", () => Open(StepPage(setup, Step.Mode, -1)));
        return page;
    }

    private Page ChoosePin(Setup setup)
    {
        var page = new Page("For your trusted person", unlocked: setup.Changing);
        page.Paragraph($"Please choose a PIN of at least {Pin.MinLength} digits and type it twice. Keep it to yourself.");
        var pin = page.PinField("PIN");
        var again = page.PinField("PIN again");
        var error = page.Error();
        var save = page.Button("Save PIN", () =>
        {
            setup.Pin = pin.Text;
            Open(StepPage(setup, Step.Pin, 1));
        }, main: true);
        page.Button("Back", () => Open(StepPage(setup, Step.Pin, -1)));
        void Check()
        {
            error.Text = pin.Text.Length > 0 && !Pin.IsValid(pin.Text) ? $"At least {Pin.MinLength} digits."
                : again.Text.Length > 0 && again.Text.Length >= pin.Text.Length && again.Text != pin.Text ? "The PINs don't match."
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
        var page = new Page("Email your trusted person?", unlocked: setup.Changing);
        page.Paragraph("If you like, KeepTomorrow emails them when you ask for an unlock without their PIN, when the lock " +
            "is removed, or when this PC stops checking in. Never about what you browse.");
        var email = page.TextField("Their email address", setup.Contact?.Email);
        var badEmail = page.Error();
        var name = page.TextField("Your first name (optional)", setup.Contact?.Name);
        var nameHint = page.Paragraph("");
        var agreed = page.Check( // Never ticked in advance.
            "I agree that this PC sends my trusted person's email address, my first name if I gave one, its " +
            "lock state and a daily check-in to KeepTomorrow's server, which emails them when an unlock is " +
            "requested, the lock is removed or check-ins stop. This shows KeepTomorrow that I use a " +
            "self-exclusion tool.");
        page.Paragraph("To withdraw it later, change who can unlock it or remove the lock. More at keeptomorrow.app/privacy.");
        void Next(Contact? contact)
        {
            setup.Contact = contact;
            Open(StepPage(setup, Step.Email, 1));
        }
        var next = page.Button("Continue", () => Next(Contact.Of(email.Text, name.Text)), main: true);
        page.Button("Don't email anyone", () => Next(null));
        page.Button("Back", () => Open(StepPage(setup, Step.Email, -1)));
        void Check()
        {
            badEmail.Text = email.Text.Trim().Length > 0 && Contact.ParseEmail(email.Text) is null ? "That isn't an email address." : "";
            var nameOk = Contact.IsName(name.Text);
            nameHint.Text = nameOk ? "Shown in emails so they know who it's about." : "Only letters, spaces, hyphens and apostrophes, up to 40.";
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
        var page = new Page("Block more?");
        page.Paragraph("Gambling is always blocked. These are optional. You can switch them on later at any time.");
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
            ? $"Once locked, switching one off needs {Texts.ApprovalBy(setup.Mode!.Value)}."
            : "At Light level, you can switch these on or off anytime.");
        page.Button("Continue", () => Open(StepPage(setup, Step.Categories, 1)), main: true);
        page.Button("Back", () => Open(StepPage(setup, Step.Categories, -1)));
        return page;
    }

    private Page ConfirmLock(Setup setup)
    {
        var level = setup.Changing ? status.Level : setup.Level;
        var needsUnlock = Levels.RequiresUnlock(level);
        var mode = setup.Mode ?? UnlockMode.WaitingPeriod;
        IEnumerable<Category> extras = setup.Changing || setup.Upgrading ? status.On() : setup.Categories.Order();
        var page = new Page(needsUnlock ? "Ready to lock" : "Ready to protect", unlocked: setup.Changing);
        List<string> points =
        [
            $"Restriction level: {Texts.LevelTitle(level)} (Free).",
            "Gambling sites are blocked on this PC.",
        ];
        if (extras.Any()) points.Add($"Also blocked: {string.Join(", ", extras.Select(Texts.Title))}.");
        if (!setup.Changing)
        {
            if (Levels.LocksAdminAccount(level))
            {
                points.Add("Your Windows account becomes a standard account, so KeepTomorrow can't be uninstalled or stopped.");
                points.Add("Apps that get around the filter, like Tor Browser, Psiphon and Opera, are closed.");
            }
            else if (Levels.BlocksBypasses(level))
            {
                points.Add("Your Windows account stays an administrator.");
                points.Add("Apps that get around the filter, like Tor Browser, Psiphon and Opera, are closed.");
            }
            else
            {
                points.Add("Your Windows account stays an administrator, and you can switch protection off or uninstall anytime.");
            }
        }
        if (needsUnlock)
        {
            points.Add($"To unlock, downgrade or remove the lock you need {Texts.ApprovalBy(mode)}.");
            if (mode == UnlockMode.TrustedPerson)
            {
                if (Levels.LocksAdminAccount(level)) points.Add("Your trusted person gets a recovery code to write down.");
                points.Add(setup.Contact is { } contact ? $"{contact.Email} gets lock emails once they confirm." : "No one gets lock emails.");
            }
        }
        if (setup.Changing && status.Mode == UnlockMode.TrustedPerson && Levels.LocksAdminAccount(level))
            points.Add("The old recovery code stops working.");
        page.Bullets(points);
        var error = page.Error();
        var emails = needsUnlock && mode == UnlockMode.TrustedPerson ? setup.Contact : null;
        var actionText = !needsUnlock ? "Turn on Light protection" : setup.Upgrading ? $"Upgrade to {Texts.LevelTitle(level)}" : "Lock now";
        page.Button(actionText, async () =>
        {
            var req = needsUnlock
                ? new Request(Command.Lock, unlockPin, mode, setup.Pin, [.. setup.Categories], emails, level)
                : new Request(Command.Lock, Categories: [.. setup.Categories], Level: RestrictionLevel.Light);
            var response = await Send(req);
            if (!response.Ok) error.Text = response.Error;
            else if (response.RecoveryCode is { } code) Open(HandOver(code, setup.Changing));
            else Open(Locked(setup.Changing, level));
        }, filled: true); // Not on Enter: locking is a step to take on purpose.
        page.Button("Back", () => Open(StepPage(setup, Step.Confirm, -1)));
        return page;
    }

    /// <summary>The recovery code is shown once, so the trusted person should be the one to see it.</summary>
    private Page HandOver(string code, bool changing)
    {
        var page = new Page("For your trusted person");
        page.Paragraph("Your trusted person gets a recovery code. It's shown only once, so please hand the PC to them now.");
        page.Button("Show the code", () => Open(RecoveryCode(code, changing)), main: true);
        return page;
    }

    private Page RecoveryCode(string code, bool changing)
    {
        var page = new Page("Recovery code");
        page.Code(code);
        page.Paragraph("Please write it down and keep it somewhere safe. It's shown only once.");
        page.Paragraph($"If KeepTomorrow ever stops working, this is the password of the Windows account {Protocol.AdminAccount}, which can remove it.");
        var written = page.Check("I wrote it down.");
        var done = page.Button("Done", () => Open(Locked(changing, RestrictionLevel.Strict)), main: true);
        done.Enabled = false;
        written.CheckedChanged += (_, _) => done.Enabled = written.Checked;
        return page;
    }

    /// <summary>Strict locking takes the account's admin rights, but the open sign-in keeps them until it ends.</summary>
    private Page Locked(bool changing, RestrictionLevel level)
    {
        if (changing) return Home("Locked again.");
        if (!Levels.LocksAdminAccount(level)) return Home($"{Texts.LevelTitle(level)} protection is on.");
        if (!SignInIsAdmin()) return Home("Locked.");
        var page = new Page("Locked");
        page.Paragraph("Gambling sites are blocked on this PC.");
        page.Paragraph("One last step: please sign out of Windows once. Until you do, this sign-in still has admin rights. Save your work first.");
        page.Button("Sign out now", SignOut, filled: true);
        page.Button("Later", () => Open(Home(null)));
        return page;
    }

    /// <summary>Instant upgrade from Standard to Strict, keeping the existing unlock mode, PIN and trusted person.</summary>
    private Page UpgradeToStrict()
    {
        var page = new Page("Upgrade to Strict");
        page.Paragraph("You can always upgrade to a stricter level right away. Your existing unlock method, categories and trusted person stay the same.");
        AddLevelPicker(page, RestrictionLevel.Strict, min: RestrictionLevel.Strict);
        var error = page.Error();
        page.Button("Upgrade to Strict", async () =>
        {
            var response = await Send(new Request(Command.Lock, Level: RestrictionLevel.Strict));
            if (!response.Ok) error.Text = response.Error;
            else if (response.RecoveryCode is { } code) Open(HandOver(code, changing: false));
            else Open(Locked(changing: false, RestrictionLevel.Strict));
        }, filled: true);
        page.Button("Back", () => Open(Home(null)));
        return page;
    }

    /// <summary>Downgrading to a lighter restriction level after an unlock has been approved.</summary>
    private Page DowngradeLevel()
    {
        var max = (RestrictionLevel)((int)status.Level - 1);
        var picked = max;
        var page = new Page("Change restriction level", unlocked: true);
        page.Paragraph("Choose a lighter level. After this change, KeepTomorrow locks again (or switches to Light filter mode).");
        var picker = AddLevelPicker(page, picked, max: max);
        var error = page.Error();
        var apply = page.Button($"Switch to {Texts.LevelTitle(picked)}", async () =>
        {
            var leavingStrict = Levels.LocksAdminAccount(status.Level);
            var response = await Send(new Request(Command.Lock, unlockPin, Level: picked));
            if (!response.Ok)
            {
                error.Text = response.Error;
                return;
            }
            var note = leavingStrict
                ? $"Switched to {Texts.LevelTitle(picked)}. Sign out of Windows once to restore admin rights."
                : $"Switched to {Texts.LevelTitle(picked)}.";
            Open(Home(note));
        }, main: true);
        picker.LevelChanged += level =>
        {
            picked = level;
            apply.Text = $"Switch to {Texts.LevelTitle(level)}";
        };
        page.Button("Back", () => Open(Unlocked()));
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
            problems.Add($"Not in place: {string.Join(", ", missing)}. KeepTomorrow puts it back within a few minutes. If it stays, please restart the PC.");
        }
        var signedInAsAdmin = Levels.LocksAdminAccount(level) && SignInIsAdmin();
        if (signedInAsAdmin) problems.Add("This sign-in still has admin rights. Please sign out of Windows once.");

        var page = new Page(problems.Count == 0 ? "Protected" : "Not fully protected");
        if (note is not null) page.Paragraph(note);
        page.Paragraph($"Gambling sites are blocked on this PC. Restriction level: {Texts.LevelTitle(level)}.");
        if (problems.Count > 0)
        {
            page.Error().Text = "Some protection is missing:";
            page.Bullets(problems);
        }
        if (needsUnlock) TrustedPersonEmails(page);
        var offered = status.Available.Length > 0; // Builds from the public repo have no category lists.
        if (offered) page.Heading("Also block");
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
                        message.Text = "Switching it off needs an unlock first.";
                        return;
                    }
                    var off = await Send(new Request(Command.SetCategories, Categories: [.. categories.Where(c => c != category)]));
                    if (off.Ok) Open(Home(null));
                    else message.Text = off.Error;
                    return;
                }
                if (needsUnlock && !Confirm($"Block {Texts.Title(category)}?", $"Switching it off later needs {Texts.ApprovalBy(mode)}.", "Block")) return;
                var response = await Send(new Request(Command.SetCategories, Categories: [.. categories, category]));
                if (response.Ok) Open(Home(null));
                else message.Text = response.Error;
            };
        }
        if (needsUnlock)
        {
            page.Paragraph(offered ? $"Unlocking, downgrading or switching one off needs {Texts.ApprovalBy(mode)}." : $"Unlocking or downgrading needs {Texts.ApprovalBy(mode)}.");
        }
        else
        {
            page.Paragraph("At Light level you can switch categories off, turn protection off, or upgrade to a stricter level anytime.");
        }
        if (level == RestrictionLevel.Light)
        {
            page.ContentButton("Upgrade restriction level", () => Open(ChooseLevel(new Setup(changing: false, upgrading: true) { Level = RestrictionLevel.Standard })));
            page.Button("Turn off protection", async () =>
            {
                if (!Confirm("Turn off protection?", "Gambling sites won't be blocked anymore, and you can uninstall KeepTomorrow.", "Turn off")) return;
                var response = await Send(new Request(Command.Remove));
                if (response.Ok) Open(Welcome("Protection is off."));
                else message.Text = response.Error;
            });
        }
        else
        {
            if (level == RestrictionLevel.Standard) page.ContentButton("Upgrade to Strict", () => Open(UpgradeToStrict()));
            page.Button("Unlock options", () => Open(UnlockOptions()));
        }
        page.Button("Report a wrongly blocked site", () => Open(Report()));
        if (signedInAsAdmin) page.Button("Sign out now", SignOut, filled: true);
        return page;
    }

    /// <summary>Whether the trusted person gets lock emails, if the user chose to email them.</summary>
    private void TrustedPersonEmails(Page page)
    {
        if (status.Contact is not { Email: var email } || status.Trusted is not { } trusted) return;
        page.Heading("Trusted person");
        page.Paragraph(trusted switch
        {
            Trusted.Sending => $"Emailing {email} to ask them to confirm…",
            Trusted.Waiting => $"We emailed {email}. Waiting for them to confirm.",
            Trusted.Confirmed => $"{email} gets lock emails.",
            Trusted.Stopped => $"{email} doesn't get lock emails: they stopped them, or didn't confirm within 7 days.",
            Trusted.Limited => "Too many confirm emails were sent today. We'll try again tomorrow.",
            _ => $"The email to {email} couldn't be sent. We'll keep trying.",
        });
        if (trusted is Trusted.Waiting or Trusted.Stopped)
        {
            page.ContentButton("Send the confirm email again", async () => Open(Home((await Send(new Request(Command.ResendConfirmEmail))).Error)));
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
        var page = new Page("Report a wrongly blocked site");
        page.Paragraph("Tell us which site is blocked by mistake, and we'll fix the list for everyone.");
        var site = page.TextField("Site, for example example.com");
        page.Paragraph("Only the site's name is sent, and our server doesn't keep IP addresses.");
        var send = page.Button("Send report", async () =>
        {
            using var http = Server.Client();
            var sent = await Wait(() => Reports.SendAsync(http, Reports.DomainFrom(site.Text)!));
            Open(Home(sent ? "Thank you. We'll check it." : "Couldn't send the report. Please try again later."));
        }, main: true);
        send.Enabled = false;
        site.TextChanged += (_, _) => send.Enabled = Reports.DomainFrom(site.Text) is not null;
        page.Button("Back", () => Open(Home(null)));
        return page;
    }

    private Page UnlockOptions(string? error = null) => status.Ready ? Unlocked() : UnlockPage(error);

    /// <summary>The ways out: the trusted person's PIN, and the waiting period.</summary>
    private Page UnlockPage(string? note)
    {
        var mode = status.Mode!.Value;
        var page = new Page("Unlock");
        if (mode == UnlockMode.TrustedPerson)
        {
            page.Heading("Trusted person");
            var field = page.PinField("PIN");
            var error = page.Error();
            var unlock = page.ContentButton("Unlock", async () =>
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
                error.Text = status.TryAgainAt is { } at && at > DateTimeOffset.UtcNow
                    ? $"{response.Error} Try again in {Texts.Duration(at - DateTimeOffset.UtcNow)}."
                    : response.Error;
            }, main: true);
            unlock.Enabled = false;
            field.TextChanged += (_, _) => unlock.Enabled = field.Text.Length > 0;
            page.Heading("Can't reach your trusted person?");
        }
        if (status.ReadyAt is not { } readyAt)
        {
            page.Paragraph($"Ask for an unlock. It opens in {Unlock.WaitingDays(mode)} days, then stays open for {Unlock.OpenDays} days.");
            page.ContentButton("Ask for an unlock", async () => Open(UnlockPage((await Send(new Request(Command.RequestUnlock))).Error)));
        }
        else
        {
            var left = page.Paragraph("");
            void Show() => left.Text = DateTimeOffset.UtcNow < readyAt
                ? $"You asked for an unlock. It opens in {Texts.Duration(readyAt - DateTimeOffset.UtcNow)}, on {readyAt.ToLocalTime():f}."
                : "You asked for an unlock. It opens as soon as KeepTomorrow can check the date online, so keep this PC connected.";
            Show();
            page.Tick = async () =>
            {
                Show();
                if (DateTimeOffset.UtcNow < readyAt) return;
                var response = await Send(new Request(Command.Status)); // The service decides: it goes by our server's clock.
                if (current == page && (status.Ready || status.ReadyAt != readyAt)) Open(UnlockOptions(response.Error));
            };
            page.ContentButton("Cancel the request", async () => Open(UnlockPage((await Send(new Request(Command.CancelUnlock))).Error)));
        }
        if (note is not null) page.Error().Text = note;
        page.Button("Back", () => Open(Home(null)));
        return page;
    }

    /// <summary>The one change an unlock allows. It carries the trusted person's PIN, or none after the waiting period.</summary>
    private Page Unlocked()
    {
        var page = new Page("Unlocked", unlocked: true);
        page.Paragraph("Choose one thing to do. After that, KeepTomorrow locks again.");
        var error = page.Error();
        if (status.On().Length > 0)
        {
            page.ContentButton("Switch off the extra categories", async () =>
            {
                var response = await Send(new Request(Command.SetCategories, unlockPin, Categories: []));
                if (response.Ok) Open(Home("Extra categories are off."));
                else error.Text = response.Error;
            });
        }
        page.ContentButton("Change restriction level", () => Open(DowngradeLevel()));
        page.ContentButton("Change who can unlock it", () => Open(ChooseMode(new Setup(changing: true) { Level = status.Level, Contact = status.Contact })));
        page.ContentButton("Remove the lock", async () =>
        {
            var removeText = Levels.LocksAdminAccount(status.Level)
                ? "Your Windows account gets its admin rights back, and KeepTomorrow can be uninstalled."
                : "Gambling sites won't be blocked anymore, and KeepTomorrow can be uninstalled.";
            if (!Confirm("Remove the lock?", removeText, "Remove")) return;
            if (current != page) return; // The window was left while asking, which ended the unlock.
            var response = await Send(new Request(Command.Remove, unlockPin));
            var doneText = Levels.LocksAdminAccount(status.Level)
                ? "The lock is removed. Sign out of Windows once, then you can uninstall KeepTomorrow."
                : "The lock is removed. You can uninstall KeepTomorrow now.";
            if (response.Ok) Open(Welcome(doneText));
            else error.Text = response.Error;
        });
        page.Button("Back", () => Open(Home(null)));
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
        var question = new TaskDialogPage { Caption = "KeepTomorrow", Heading = heading, Text = text, Buttons = { agree, TaskDialogButton.Cancel } };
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
