using System.ComponentModel;
using System.Diagnostics;
using KeepTomorrow.App;

namespace KeepTomorrow.PhoneSetup;

internal sealed class SetupForm : Form
{
    private const string LicenseUrl = "https://developer.android.com/studio/terms";
    private readonly Label stage = new() { Dock = DockStyle.Top, AutoSize = true, Font = Theme.Bold };
    private readonly Band band;
    private Page? current;
    private PhoneBridge bridge = null!; // Created after the tools have been downloaded and checked.
    private CancellationTokenSource? operation;
    private bool closing;
    private bool provisioning;

    public SetupForm()
    {
        Text = Strings.Get("window.title");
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
        band = new Band(ChooseLanguage) { Text = Strings.Get("window.band") };
        Controls.Add(band);
        Shown += (_, _) => Welcome();
    }

    private void ChooseLanguage()
    {
        if (provisioning || operation is not null) return;
        if (LanguagePicker.ShowDialog(this) is not { } chosen || chosen == Strings.ResolveLanguage()) return;
        Strings.SetLanguage(chosen);
        Text = Strings.Get("window.title");
        band.Text = Strings.Get("window.band");
        band.Invalidate();
        stage.Font = Theme.Bold;
        Welcome();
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

    private static string Prepare => Strings.Get("stage.prepare");
    private static string Connect => Strings.Get("stage.connect");
    private static string Check => Strings.Get("stage.check");
    private static string Finish => Strings.Get("stage.finish");

    private void Welcome()
    {
        var page = Open(Prepare, Strings.Get("welcome.title"));
        page.Paragraph(Strings.Get("welcome.intro"));
        page.Heading(Strings.Get("welcome.need_heading"));
        page.Bullets([
            Strings.Get("welcome.need_phone"),
            Strings.Get("welcome.need_backup"),
            Strings.Get("welcome.need_clean"),
        ]);
        page.Heading(Strings.Get("welcome.tools_heading"));
        page.Paragraph(Strings.Get("welcome.tools_body"));
        page.ContentButton(Strings.Get("welcome.read_license"), OpenLicense);
        var terms = page.Check(Strings.Get("welcome.accept_terms"));
        var next = page.Button(Strings.Get("welcome.prepare_action"), () => Run(Prepare, Strings.Get("welcome.preparing_title"), async (progress, ct) =>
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
        catch (Win32Exception) { MessageBox.Show(this, LicenseUrl, Strings.Get("welcome.license_dialog_title")); }
    }

    private void ChooseConnection()
    {
        var page = Open(Connect, Strings.Get("connect.title"));
        page.Paragraph(Strings.Get("connect.tools_ready"));
        page.Heading(Strings.Get("connect.wifi_heading"));
        page.Paragraph(Strings.Get("connect.wifi_body"));
        page.ContentButton(Strings.Get("connect.use_wifi"), Pair);
        page.Heading(Strings.Get("connect.usb_heading"));
        page.Paragraph(Strings.Get("connect.usb_body"));
        page.ContentButton(Strings.Get("connect.use_usb"), Usb);
    }

    private static void DeveloperOptions(Page page)
    {
        page.Heading(Strings.Get("dev.heading"));
        page.Paragraph(Strings.Get("dev.body"));
    }

    private void Pair()
    {
        var page = Open(Connect, Strings.Get("pair.title"));
        DeveloperOptions(page);
        page.Paragraph(Strings.Get("pair.body"));
        var address = page.TextField(Strings.Get("pair.address_label"));
        var code = page.PinField(Strings.Get("pair.code_label"));
        code.MaxLength = 6;
        var next = page.Button(Strings.Get("pair.action"), () =>
        {
            var endpoint = address.Text.Trim();
            var digits = code.Text;
            Run(Connect, Strings.Get("pair.progress_title"), async (_, ct) =>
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
        page.Button(Strings.Get("common.back"), ChooseConnection);
    }

    private void ConnectPaired()
    {
        var page = Open(Connect, Strings.Get("connect_paired.title"));
        page.Paragraph(Strings.Get("connect_paired.accepted"));
        page.Paragraph(Strings.Get("connect_paired.body"));
        var address = page.TextField(Strings.Get("connect_paired.address_label"));
        var next = page.Button(Strings.Get("connect_paired.action"), () =>
        {
            var endpoint = address.Text.Trim();
            Run(Connect, Strings.Get("connect_paired.progress_title"), async (_, ct) =>
            {
                await bridge.ConnectAsync(endpoint, ct);
                await ShowDevices(ct);
            }, ConnectPaired);
        }, main: true);
        next.Enabled = false;
        address.TextChanged += (_, _) => next.Enabled = address.Text.Trim().Length > 0;
        page.Button(Strings.Get("common.back"), ChooseConnection);
    }

    private void Usb()
    {
        var page = Open(Connect, Strings.Get("usb.title"));
        DeveloperOptions(page);
        page.Paragraph(Strings.Get("usb.body"));
        page.Paragraph(Strings.Get("usb.trouble"));
        page.Button(Strings.Get("usb.find_action"), Search, main: true);
        page.Button(Strings.Get("common.back"), ChooseConnection);
    }

    private void Search() => Run(Connect, Strings.Get("devices.searching_title"), (_, ct) => ShowDevices(ct), ChooseConnection);

    private async Task ShowDevices(CancellationToken ct)
    {
        var devices = await bridge.DevicesAsync(ct);
        ct.ThrowIfCancellationRequested();
        var page = Open(Connect, Strings.Get("devices.title"));
        page.Paragraph(Strings.Get("devices.intro"));
        if (devices.Count == 0)
        {
            page.Paragraph(Strings.Get("devices.none"));
            page.Bullets([
                Strings.Get("devices.hint_unlock"),
                Strings.Get("devices.hint_cable"),
                Strings.Get("devices.hint_transfer"),
                Strings.Get("devices.hint_wifi"),
            ]);
        }
        foreach (var device in devices)
        {
            page.Heading(ModelName(device));
            page.Paragraph(Strings.Format("devices.id", device.Serial));
            if (device.State == "device" && device.TransportId > 0)
                page.ContentButton(Strings.Format("devices.check_action", ModelName(device)), () => Inspect(device));
            else
                page.Paragraph(Strings.Get(device.State == "unauthorized" ? "devices.unauthorized" : "devices.not_ready"));
        }
        page.Button(Strings.Get("common.refresh"), Search);
        page.Button(Strings.Get("common.change_connection"), ChooseConnection);
    }

    private static string ModelName(PhoneDevice device) => string.IsNullOrWhiteSpace(device.Model) ? Strings.Get("common.android_phone") : device.Model;

    private void Inspect(PhoneDevice device) => Run(Check, Strings.Format("inspect.progress_title", ModelName(device)), async (_, ct) =>
    {
        var checks = await bridge.InspectAsync(device, ct);
        ct.ThrowIfCancellationRequested();
        var page = Open(Check, Strings.Get(checks.Eligible ? "inspect.title_ready" : "inspect.title_needs_check"));
        page.Paragraph($"{ModelName(device)}   ·   {device.Serial}");
        foreach (var item in checks.Items)
        {
            var mark = Strings.Get(item.Passed switch { true => "inspect.mark_ok", false => "inspect.mark_fail", null => "inspect.mark_unknown" });
            page.Heading($"{mark}  {item.Label}");
            page.Paragraph(item.Detail);
        }
        if (checks.Eligible)
            page.Button(Strings.Get("inspect.review_action"), () => Review(device, checks.AlreadyOwner), main: true);
        else
        {
            if (checks.Items.Any(item => item.Passed is null))
                page.Paragraph(Strings.Get("inspect.unknown_note"));
            page.Button(Strings.Get("inspect.check_again"), () => Inspect(device), main: true);
        }
        page.Button(Strings.Get("inspect.choose_another"), Search);
    }, Search);

    private void Review(PhoneDevice device, bool alreadyOwner)
    {
        var page = Open(Finish, Strings.Get(alreadyOwner ? "review.title_resume" : "review.title_enroll"));
        page.Heading(ModelName(device));
        page.Paragraph(Strings.Format("devices.id", device.Serial));
        page.Paragraph(Strings.Get(alreadyOwner ? "review.body_resume" : "review.body_enroll"));
        page.Paragraph(Strings.Get("review.lock_note"));
        var consent = page.Check(Strings.Get(alreadyOwner ? "review.consent_resume" : "review.consent_enroll"));
        var next = page.Button(Strings.Get(alreadyOwner ? "review.action_resume" : "review.action_enroll"), () =>
            Run(Finish, Strings.Get("review.progress_title"), async (progress, ct) =>
            {
                var apk = await SetupDownloads.DownloadAppAsync(progress, ct);
                await bridge.ProvisionAsync(device, apk, allowEnrollment: !alreadyOwner, progress, ct);
                ct.ThrowIfCancellationRequested();
                Complete(device);
            }, () => Inspect(device), installing: true), filled: true);
        next.Enabled = false;
        consent.CheckedChanged += (_, _) => next.Enabled = consent.Checked;
        page.Button(Strings.Get("common.back"), () => Inspect(device));
    }

    private void Complete(PhoneDevice device)
    {
        var page = Open(Finish, Strings.Get("complete.title"));
        page.Paragraph(Strings.Format("complete.opened", ModelName(device)));
        page.Paragraph(Strings.Get("complete.next_steps"));
        page.Paragraph(Strings.Get("complete.restore_accounts"));
        page.Button(Strings.Get("common.done"), Close, main: true);
    }

    private async void Run(string step, string title, Func<IProgress<string>, CancellationToken, Task> work,
        Action back, bool installing = false)
    {
        if (operation is not null) return;
        using var cancel = new CancellationTokenSource();
        operation = cancel;
        provisioning = installing;
        var page = Open(step, title);
        var message = page.Paragraph(Strings.Get("run.keep_open"));
        var progress = new Progress<string>(text => { if (current == page) message.Text = text; });
        if (!installing) page.Button(Strings.Get("common.cancel"), cancel.Cancel);
        Exception? failure = null;
        try { await work(progress, cancel.Token); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex) { failure = ex; }
        finally { operation = null; provisioning = false; }
        if (closing) { Close(); return; }
        if (failure is not null)
        {
            var failed = Open(step, Strings.Get("run.failed_title"));
            failed.Paragraph(failure.Message);
            if (failure is SetupFailureException rich)
            {
                if (rich.Hints.Count > 0)
                {
                    failed.Heading(Strings.Get("run.how_to_fix"));
                    failed.Bullets(rich.Hints);
                }
                if (!string.IsNullOrWhiteSpace(rich.Detail))
                    failed.Paragraph(Strings.Format("run.technical_detail", rich.Detail));
                failed.Button(Strings.Get("common.try_again"), back, main: true);
                if (rich.SuggestUsb) failed.Button(Strings.Get("run.use_usb_instead"), Usb);
                else if (step != Prepare) failed.Button(Strings.Get("common.change_connection"), ChooseConnection);
            }
            else
            {
                failed.Button(Strings.Get("common.try_again"), back, main: true);
                if (step != Prepare) failed.Button(Strings.Get("common.change_connection"), ChooseConnection);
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
                Strings.Get("run.close_confirm"),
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
