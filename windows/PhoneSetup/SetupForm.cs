using System.ComponentModel;
using System.Diagnostics;
using KeepTomorrow.App;

namespace KeepTomorrow.PhoneSetup;

internal sealed class SetupForm : Form
{
    private const string LicenseUrl = "https://developer.android.com/studio/terms";
    private readonly Label stage = new() { Dock = DockStyle.Top, AutoSize = true, Font = Theme.Bold };
    private Page? current;
    private PhoneBridge bridge = null!; // Created after the tools have been downloaded and checked.
    private CancellationTokenSource? operation;
    private bool closing;
    private bool provisioning;

    public SetupForm()
    {
        Text = "KeepTomorrow Phone Setup";
        Icon = new Icon(typeof(SetupForm).Assembly.GetManifestResourceStream("KeepTomorrow.ico")!);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = LogicalToDeviceUnits(new Size(650, 690));
        Height = Math.Min(Height, Screen.FromControl(this).WorkingArea.Height);
        MinimumSize = LogicalToDeviceUnits(new Size(490, 500));
        if (Theme.Colored)
        {
            BackColor = Theme.Morning;
            ForeColor = Theme.Ink;
            stage.ForeColor = Theme.Sky;
        }
        stage.Padding = new Padding(LogicalToDeviceUnits(24), LogicalToDeviceUnits(12), 0, 0);
        Controls.Add(stage);
        Controls.Add(new Band { Text = "KeepTomorrow  ·  Phone setup" });
        Shown += (_, _) => Welcome();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.StyleTitleBar(Handle);
    }

    private Page Open(string step, string title)
    {
        var old = current;
        var page = new Page(title);
        current = page;
        stage.Text = step;
        AcceptButton = null;
        Controls.Add(page);
        page.BringToFront();
        if (old is not null)
        {
            Controls.Remove(old);
            BeginInvoke(old.Dispose);
        }
        BeginInvoke(() =>
        {
            if (current != page) return;
            ActiveControl = page.FirstField;
            AcceptButton = page.Main;
        });
        return page;
    }

    private const string Prepare = "1 of 4   ·   Prepare";
    private const string Connect = "2 of 4   ·   Connect your phone";
    private const string Check = "3 of 4   ·   Check your phone";
    private const string Finish = "4 of 4   ·   Finish setup";

    private void Welcome()
    {
        var page = Open(Prepare, "Set up Strict mode on Android");
        page.Paragraph("Install KeepTomorrow from this PC for Strict (device-owner) protection, then choose your lock on the phone. Light and Standard levels don’t need a PC.");
        page.Heading("What you’ll need");
        page.Bullets(["Your personal Android phone. Use Wi-Fi on Android 11 or newer, or a USB data cable on Android 10 or newer.",
            "A recent backup, your passwords and access to sign-in codes. You may need to remove accounts from the phone temporarily.",
            "A phone without work management or a work profile. If a blocker already protects this phone, leave it in place and use a spare phone for setup."]);
        page.Heading("Connect with Google’s Android tools");
        page.Paragraph("Setup downloads Android SDK Platform-Tools from Google.");
        page.ContentButton("Read Google’s SDK license", OpenLicense);
        var terms = page.Check("I accept the Android SDK License Agreement.");
        var next = page.Button("Prepare tools", () => Run(Prepare, "Preparing Android tools", async (progress, ct) =>
        {
            bridge = new PhoneBridge(await SetupDownloads.PrepareToolsAsync(progress, ct));
            ct.ThrowIfCancellationRequested();
            ChooseConnection();
        }, Welcome), main: true);
        next.Enabled = false;
        terms.CheckedChanged += (_, _) => next.Enabled = terms.Checked;
    }

    private void OpenLicense()
    {
        try { Process.Start(new ProcessStartInfo(LicenseUrl) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception) { MessageBox.Show(this, LicenseUrl, "Google’s Android SDK license"); }
    }

    private void ChooseConnection()
    {
        var page = Open(Connect, "How will you connect?");
        page.Paragraph("✓  Android tools ready");
        page.Heading("Wi-Fi");
        page.Paragraph("For Android 11 or newer. Put the phone and PC on the same trusted Wi-Fi network. Use a cable if the network keeps devices apart.");
        page.ContentButton("Use Wi-Fi", Pair);
        page.Heading("USB cable");
        page.Paragraph("Works on Android 10 or newer. Use a cable that transfers data and keep the phone unlocked.");
        page.ContentButton("Use a USB cable", Usb);
    }

    private static void DeveloperOptions(Page page)
    {
        page.Heading("On your phone");
        page.Paragraph("Open Settings → About phone. Tap Build number seven times and enter the phone’s screen lock if asked. On Samsung, Build number is under Software information.");
    }

    private void Pair()
    {
        var page = Open(Connect, "Pair over Wi-Fi");
        DeveloperOptions(page);
        page.Paragraph("Find Developer options in Settings. Turn on Wireless debugging and allow this network. Tap Pair device with pairing code. Keep that small window open and turn off any VPN on your phone or PC.");
        var address = page.TextField("IP address and pairing port from the small window (e.g. 192.168.1.8:37123)");
        var code = page.PinField("Six-digit pairing code");
        code.MaxLength = 6;
        var next = page.Button("Pair phone", () =>
        {
            var endpoint = address.Text.Trim();
            var digits = code.Text;
            Run(Connect, "Pairing with your phone", async (_, ct) =>
            {
                await bridge.PairAsync(endpoint, digits, ct);
                ct.ThrowIfCancellationRequested();
                ConnectPaired();
            }, Pair);
        }, main: true);
        void Ready() => next.Enabled = address.Text.Trim().Length > 0 && code.Text.Length == 6;
        address.TextChanged += (_, _) => Ready();
        code.TextChanged += (_, _) => Ready();
        Ready();
        page.Button("Back", ChooseConnection);
    }

    private void ConnectPaired()
    {
        var page = Open(Connect, "Connect the paired phone");
        page.Paragraph("✓  Pairing accepted");
        page.Paragraph("Close the pairing-code window. On the main Wireless debugging screen, find IP address & port. The connection port is different from the pairing port.");
        var address = page.TextField("IP address and connection port (e.g. 192.168.1.8:40851)");
        var next = page.Button("Connect", () =>
        {
            var endpoint = address.Text.Trim();
            Run(Connect, "Connecting to your phone", async (_, ct) =>
            {
                await bridge.ConnectAsync(endpoint, ct);
                await ShowDevices(ct);
            }, ConnectPaired);
        }, main: true);
        next.Enabled = false;
        address.TextChanged += (_, _) => next.Enabled = address.Text.Trim().Length > 0;
        page.Button("Back", ChooseConnection);
    }

    private void Usb()
    {
        var page = Open(Connect, "Connect by USB");
        DeveloperOptions(page);
        page.Paragraph("Find Developer options in Settings and turn on USB debugging. Connect your phone with a data cable. Unlock the screen and accept “Allow USB debugging?” for this PC.");
        page.Paragraph("If the phone only charges, try another cable or USB port. If Windows needs a driver, use the USB driver from your phone’s manufacturer.");
        page.Button("Find my phone", Search, main: true);
        page.Button("Back", ChooseConnection);
    }

    private void Search() => Run(Connect, "Looking for connected phones", (_, ct) => ShowDevices(ct), ChooseConnection);

    private async Task ShowDevices(CancellationToken ct)
    {
        var devices = await bridge.DevicesAsync(ct);
        ct.ThrowIfCancellationRequested();
        var page = Open(Connect, "Choose your phone");
        page.Paragraph("Match the model and device ID to your phone. Disconnect any other phone if you’re unsure.");
        if (devices.Count == 0)
        {
            page.Paragraph("?  No phones found.");
            page.Bullets([
                "Keep your phone unlocked and watch for an 'Allow USB debugging?' popup on the screen.",
                "Try a different USB port or cable (some charging cables do not carry data).",
                "On the phone's USB notification, switch from 'Charging only' to 'File transfer'.",
                "If connecting over Wi-Fi, go back and pair again with VPNs turned off."
            ]);
        }
        foreach (var device in devices)
        {
            page.Heading(ModelName(device));
            page.Paragraph($"Device ID: {device.Serial}");
            if (device.State == "device" && device.TransportId > 0)
                page.ContentButton($"Check {ModelName(device)}", () => Inspect(device));
            else
                page.Paragraph(device.State == "unauthorized" ? "!  Approval needed. Accept this PC on the phone, then refresh."
                    : "!  This connection isn’t ready. Reconnect your phone, then refresh.");
        }
        page.Button("Refresh", Search);
        page.Button("Change connection", ChooseConnection);
    }

    private static string ModelName(PhoneDevice device) => string.IsNullOrWhiteSpace(device.Model) ? "Android phone" : device.Model;

    private void Inspect(PhoneDevice device) => Run(Check, $"Checking {ModelName(device)}", async (_, ct) =>
    {
        var checks = await bridge.InspectAsync(device, ct);
        ct.ThrowIfCancellationRequested();
        var page = Open(Check, checks.Eligible ? "Your phone is ready" : "Check these items on your phone");
        page.Paragraph($"{ModelName(device)}   ·   {device.Serial}");
        foreach (var item in checks.Items)
        {
            var mark = item.Passed switch { true => "✓", false => "!  Needs attention ·", null => "?  Unknown ·" };
            page.Heading($"{mark}  {item.Label}");
            page.Paragraph(item.Detail);
        }
        if (checks.Eligible)
            page.Button("Review setup", () => Review(device, checks.AlreadyOwner), main: true);
        else
        {
            if (checks.Items.Any(item => item.Passed is null))
                page.Paragraph("Setup couldn’t verify every requirement. Keep the phone unlocked and connected, then check again.");
            page.Button("Check again", () => Inspect(device), main: true);
        }
        page.Button("Choose another phone", Search);
    }, Search);

    private void Review(PhoneDevice device, bool alreadyOwner)
    {
        var page = Open(Finish, alreadyOwner ? "Resume on your phone" : "Allow KeepTomorrow to manage this phone?");
        page.Heading(ModelName(device));
        page.Paragraph($"Device ID: {device.Serial}");
        page.Paragraph(alreadyOwner ? "✓  KeepTomorrow already manages this phone. Setup will verify the official app and open it."
            : "Setup will install the verified KeepTomorrow app and give it Android’s device-owner permission. This lets it enforce the gambling block and prevent removal once you lock it.");
        page.Paragraph("The lock is a separate step on the phone. There you can choose a trusted person’s PIN or a waiting period.");
        var consent = page.Check(alreadyOwner ? "This is my phone. Open KeepTomorrow on it."
            : "This is my phone. I want KeepTomorrow to become its device owner.");
        var next = page.Button(alreadyOwner ? "Open KeepTomorrow" : "Set up this phone", () =>
            Run(Finish, "Setting up your phone", async (progress, ct) =>
            {
                var apk = await SetupDownloads.DownloadAppAsync(progress, ct);
                await bridge.ProvisionAsync(device, apk, allowEnrollment: !alreadyOwner, progress, ct);
                ct.ThrowIfCancellationRequested();
                Complete(device);
            }, () => Inspect(device), installing: true), filled: true);
        next.Enabled = false;
        consent.CheckedChanged += (_, _) => next.Enabled = consent.Checked;
        page.Button("Back", () => Inspect(device));
    }

    private void Complete(PhoneDevice device)
    {
        var page = Open(Finish, "Finish on your phone");
        page.Paragraph($"✓  KeepTomorrow opened on {ModelName(device)}.");
        page.Paragraph("On the phone, follow KeepTomorrow’s steps. If you choose a trusted person, hand the phone to them to enter their PIN privately. You can also choose a seven-day waiting period.");
        page.Paragraph("You can now add your personal accounts back in Android Settings and disconnect the phone.");
        page.Button("Done", Close, main: true);
    }

    private async void Run(string step, string title, Func<IProgress<string>, CancellationToken, Task> work,
        Action back, bool installing = false)
    {
        if (operation is not null) return;
        using var cancel = new CancellationTokenSource();
        operation = cancel;
        provisioning = installing;
        var page = Open(step, title);
        var message = page.Paragraph("Please keep this window open.");
        var progress = new Progress<string>(text => { if (current == page) message.Text = text; });
        if (!installing) page.Button("Cancel", cancel.Cancel);
        Exception? failure = null;
        try { await work(progress, cancel.Token); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex) { failure = ex; }
        finally { operation = null; provisioning = false; }
        if (closing) { Close(); return; }
        if (failure is not null)
        {
            var failed = Open(step, "Setup needs attention");
            failed.Paragraph(failure.Message);
            if (failure is SetupFailureException rich)
            {
                if (rich.Hints.Count > 0)
                {
                    failed.Heading("How to fix this");
                    failed.Bullets(rich.Hints);
                }
                if (!string.IsNullOrWhiteSpace(rich.Detail))
                    failed.Paragraph($"Technical detail: {rich.Detail}");
                failed.Button("Try again", back, main: true);
                if (rich.SuggestUsb) failed.Button("Use a USB cable instead", Usb);
                else if (step != Prepare) failed.Button("Change connection", ChooseConnection);
            }
            else
            {
                failed.Button("Try again", back, main: true);
                if (step != Prepare) failed.Button("Change connection", ChooseConnection);
            }
        }
        else if (cancel.IsCancellationRequested) back();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (operation is { } running)
        {
            e.Cancel = true;
            if (!closing && (!provisioning || MessageBox.Show(this,
                "A step already sent to Android may finish. You can reopen setup to check the phone. Close now?",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes))
            {
                closing = true;
                if (operation == running) running.Cancel();
                else e.Cancel = false;
            }
        }
        base.OnFormClosing(e);
    }
}
