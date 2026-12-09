using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace KeepTomorrow.PhoneSetup;

internal sealed record PhoneDevice(string Serial, string Model, string State, long TransportId);
internal sealed record PhoneCheck(string Label, bool? Passed, string Detail);
internal sealed record PhoneChecks(bool Eligible, bool AlreadyOwner, IReadOnlyList<PhoneCheck> Items);

internal sealed class SetupFailureException(
    string message,
    IReadOnlyList<string> hints,
    string? detail = null,
    bool suggestUsb = false) : InvalidOperationException(message)
{
    public IReadOnlyList<string> Hints { get; } = hints;
    public string? Detail { get; } = detail;
    public bool SuggestUsb { get; } = suggestUsb;
}

internal delegate Task<AdbReply> AdbCommand(string[] args, CancellationToken ct, int seconds = 30, string? input = null);

internal sealed class PhoneBridge(AdbCommand run, string apkHash)
{
    internal const string Package = "app.keeptomorrow";
    internal const string Admin = Package + "/.lock.AdminReceiver";
    private IPEndPoint? pairedPhone;

    public PhoneBridge(string adbPath, int serverPort = 5037) : this(new AdbClient(adbPath, serverPort).RunAsync, SetupDownloads.AppHash) { }

    public async Task PairAsync(string pairingAddress, string code, CancellationToken ct)
    {
        pairedPhone = null;
        var address = Endpoint(pairingAddress);
        if (!Regex.IsMatch(code, @"\A[0-9]{6}\z"))
            throw new InvalidOperationException("Enter the six-digit pairing code shown on the phone.");
        var reply = await run(["pair", address.ToString()], ct, input: code);
        if (!reply.Ok || !reply.Text.Contains("Successfully paired to ", StringComparison.Ordinal))
            throw PairingError(reply);
        pairedPhone = address;
    }

    public async Task ConnectAsync(string address, CancellationToken ct)
    {
        var endpoint = Endpoint(address);
        if (!endpoint.Address.Equals(pairedPhone?.Address))
            throw new InvalidOperationException("Use the connection address from the same phone you just paired.");
        if (endpoint.Equals(pairedPhone))
            throw new InvalidOperationException("Use the port on the main Wireless debugging screen. The pairing port is different.");
        var reply = await run(["connect", endpoint.ToString()], ct);
        if (!reply.Ok || !Regex.IsMatch(reply.Text, @"^(already )?connected to ", RegexOptions.Multiline))
            throw ConnectionError(reply);
    }

    private static IPEndPoint Endpoint(string value)
    {
        if (!IPEndPoint.TryParse(value.Trim(), out var endpoint) || endpoint.Port == 0 ||
            endpoint.Address.Equals(IPAddress.Any) || endpoint.Address.Equals(IPAddress.IPv6Any) ||
            endpoint.Address.Equals(IPAddress.Broadcast) || endpoint.Address.IsIPv6Multicast ||
            (endpoint.Address.GetAddressBytes() is [>= 224 and <= 239, _, _, _]))
            throw new InvalidOperationException("Enter the IP address and port shown on the phone, such as 192.168.1.12:37121.");
        return endpoint;
    }

    public async Task<IReadOnlyList<PhoneDevice>> DevicesAsync(CancellationToken ct)
    {
        var reply = await run(["devices", "-l"], ct);
        if (!reply.Ok || !reply.Text.StartsWith("List of devices attached", StringComparison.Ordinal))
            throw new InvalidOperationException("The Android connection list could not be read.");
        var devices = new List<PhoneDevice>();
        foreach (var line in reply.Text.Split('\n').Skip(1))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            string? Field(string key) => parts.FirstOrDefault(p => p.StartsWith(key + ":", StringComparison.Ordinal))?[(key.Length + 1)..];
            long.TryParse(Field("transport_id"), NumberStyles.None, CultureInfo.InvariantCulture, out var transport);
            devices.Add(new(parts[0], Field("model")?.Replace('_', ' ') ?? "Android device", parts[1], transport));
        }
        return devices;
    }

    private Task<AdbReply> OnPhone(PhoneDevice phone, string[] args, CancellationToken ct, int seconds = 30) =>
        run(["-t", phone.TransportId.ToString(CultureInfo.InvariantCulture), .. args], ct, seconds);

    // Transport IDs expire on disconnect. Also check the serial in case the adb server restarted.
    private async Task CheckTarget(PhoneDevice phone, CancellationToken ct)
    {
        if (phone.State == "device" && phone.TransportId > 0)
        {
            var current = await OnPhone(phone, ["get-serialno"], ct);
            if (current.Ok && current.Text.Trim() == phone.Serial) return;
        }
        throw new InvalidOperationException("The selected phone disconnected or changed. Refresh and select it again.");
    }

    public async Task<PhoneChecks> InspectAsync(PhoneDevice device, CancellationToken ct)
    {
        await CheckTarget(device, ct);
        async Task<string> Read(string command)
        {
            var reply = await OnPhone(device, ["shell", command], ct);
            return reply.Ok ? reply.Text : "";
        }
        var sdk = await Read("getprop ro.build.version.sdk");
        var user = await Read("am get-current-user");
        var profiles = await Read("pm list users");
        // Only user headers and account counts leave the phone.
        var accounts = await Read("dumpsys account | grep -E '^([[:space:]]*User UserInfo\\{|[[:space:]]*Accounts: [0-9]+[[:space:]]*$)'");
        var policy = await Read("dumpsys device_policy");
        var vpn = await Read("settings --user 0 get secure always_on_vpn_app");
        var wireless = device.Serial.Contains(':') || device.Serial.Contains("_adb-tls-connect.", StringComparison.Ordinal);
        return PhoneInspection.Read(sdk, wireless, user, profiles, accounts, policy, vpn);
    }

    public async Task ProvisionAsync(PhoneDevice device, string apkPath, bool allowEnrollment, IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report("Checking the selected phone again…");
        var checks = await InspectAsync(device, ct);
        if (!checks.Eligible)
            throw new InvalidOperationException("The phone is not ready. Check its current setup before continuing.");
        if (!checks.AlreadyOwner && !allowEnrollment)
            throw new InvalidOperationException("KeepTomorrow is no longer the device owner. Review the phone again before setting it up.");
        if (!File.Exists(apkPath)) throw new InvalidOperationException("The verified KeepTomorrow app file is missing.");
        using var file = File.OpenRead(apkPath); // Keep the checked bytes in place while adb reads them.
        var localHash = Convert.ToHexString(await SHA256.HashDataAsync(file, ct));
        if (!localHash.Equals(apkHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The downloaded app no longer matches the official release. Download it again.");

        await CheckTarget(device, ct);
        if (!checks.AlreadyOwner)
        {
            progress?.Report("Installing KeepTomorrow…");
            var install = await OnPhone(device, ["install", "-r", "--user", "0", Path.GetFullPath(apkPath)], ct, 180);
            if (!install.Ok || !Regex.IsMatch(install.Text, @"(?m)^Success\s*$"))
                throw InstallError(install);
        }
        var path = await OnPhone(device, ["shell", "pm path --user 0 " + Package], ct);
        var installed = Regex.Match(path.Text.Trim(), @"\Apackage:(/[A-Za-z0-9._/~+=-]+/base\.apk)\z");
        if (!path.Ok || !installed.Success)
            throw new InvalidOperationException("Android did not confirm KeepTomorrow is installed for the main user.");

        progress?.Report("Verifying the installed KeepTomorrow app…");
        var digest = await OnPhone(device, ["shell", "sha256sum " + installed.Groups[1].Value], ct);
        if (!digest.Ok || !SetupDownloads.MatchesInstalledApp(digest.Text, apkHash, checks.AlreadyOwner))
            throw new InvalidOperationException("The installed app could not be verified against this release. Setup has stopped. If you already use KeepTomorrow, you can open it on your phone.");
        if (!checks.AlreadyOwner)
        {
            progress?.Report("Asking Android to make KeepTomorrow the device owner…");
            checks = await InspectAsync(device, ct);
            if (!checks.Eligible) throw new InvalidOperationException("The phone's setup changed. Check it again before continuing.");
            if (!checks.AlreadyOwner)
            {
                var set = await OnPhone(device, ["shell", "dpm set-device-owner --user 0 " + Admin + " 2>&1"], ct, 60);
                if (!set.Ok || !set.Text.Contains("Success:", StringComparison.Ordinal))
                    throw DeviceOwnerError(set);
            }
        }
        progress?.Report("Verifying Android device ownership…");
        await CheckTarget(device, ct);
        var owner = await OnPhone(device, ["shell", "dumpsys device_policy"], ct);
        if (!owner.Ok || PhoneInspection.Management(owner.Text) != PhoneManagement.KeepTomorrow)
            throw new InvalidOperationException("KeepTomorrow is installed. Android did not confirm it as the device owner.");
        progress?.Report("Opening KeepTomorrow on your phone…");
        await CheckTarget(device, ct);
        var open = await OnPhone(device, ["shell", "am start -W --user 0 -n " + Package + "/.MainActivity"], ct, 45);
        if (!open.Ok || !Regex.IsMatch(open.Text, @"(?m)^Status: ok\s*$"))
            throw new InvalidOperationException("KeepTomorrow is the verified device owner. Open KeepTomorrow on the phone to finish.");
    }

    internal static SetupFailureException PairingError(AdbReply reply)
    {
        var combined = Combine(reply);
        var detail = ShortDetail(combined);
        if (ContainsAny(combined, "10061", "connection refused", "actively refused"))
        {
            return new(
                "Your phone refused the pairing connection on that port.",
                [
                    "Tap 'Pair device with pairing code' on your phone and keep that small popup open while clicking Pair.",
                    "Use the IP address and port shown inside the small popup, not the port on the main Wireless debugging screen.",
                    "If the popup closed or the screen turned off, reopen it and type the new port and 6-digit code."
                ],
                detail,
                suggestUsb: true);
        }
        if (ContainsAny(combined, "10060", "timed out", "unreachable", "no route", "cannot connect", "unable to connect", "failed to connect"))
        {
            return new(
                "This PC could not reach your phone over Wi-Fi.",
                [
                    "Turn off any VPN on both your phone and this PC (VPNs block local Wi-Fi pairing).",
                    "Put your phone and PC on the same Wi-Fi network (not Guest Wi-Fi or mobile data).",
                    "In Windows Settings -> Network & internet, switch this network to Private so Windows Firewall allows local setup.",
                    "If your router keeps Wi-Fi devices separate, connect with a USB data cable instead."
                ],
                detail,
                suggestUsb: true);
        }
        return new(
            "Pairing failed. The phone did not accept the pairing request.",
            [
                "Reopen 'Pair device with pairing code' on your phone and keep that small popup open while clicking Pair.",
                "Enter the new IP address, pairing port, and 6-digit code from the popup (not the main screen port).",
                "Turn off any VPN on both your phone and this PC, and make sure both are on the same Private Wi-Fi network.",
                "If Wi-Fi pairing keeps failing, use a USB data cable instead."
            ],
            detail,
            suggestUsb: true);
    }

    internal static SetupFailureException ConnectionError(AdbReply reply)
    {
        var combined = Combine(reply);
        var detail = ShortDetail(combined);
        if (ContainsAny(combined, "10061", "connection refused", "actively refused"))
        {
            return new(
                "Your phone refused the connection on that port.",
                [
                    "Check that Wireless debugging is still switched on.",
                    "Use the IP address and port shown on the main Wireless debugging screen (the port changes each time Wireless debugging restarts)."
                ],
                detail,
                suggestUsb: true);
        }
        return new(
            "Could not connect to the paired phone over Wi-Fi.",
            [
                "Use the IP address and port on the main Wireless debugging screen (not the pairing popup port).",
                "Keep Wireless debugging turned on and the phone unlocked.",
                "Turn off any VPN on your phone or PC, and check that both stay on the same Wi-Fi network."
            ],
            detail,
            suggestUsb: true);
    }

    internal static SetupFailureException InstallError(AdbReply reply)
    {
        var combined = Combine(reply);
        var detail = ShortDetail(combined);
        if (ContainsAny(combined, "INSTALL_FAILED_UPDATE_INCOMPATIBLE", "INSTALL_FAILED_VERSION_DOWNGRADE"))
        {
            return new(
                "An incompatible version of KeepTomorrow is already installed on this phone.",
                [
                    "Uninstall the existing KeepTomorrow app from your phone first (the Google Play edition and direct edition cannot overwrite each other).",
                    "Then click Try again."
                ],
                detail);
        }
        if (ContainsAny(combined, "INSTALL_FAILED_USER_RESTRICTED", "INSTALL_CANCELED_BY_USER"))
        {
            return new(
                "Android blocked installing KeepTomorrow over the debugging connection.",
                [
                    "Watch your phone screen and tap Allow if an install prompt appears.",
                    "On Xiaomi / MIUI / HyperOS, turn on 'Install via USB' and 'USB debugging (Security settings)' in Developer options.",
                    "On OPPO / Realme / OnePlus, turn on 'Disable permission monitoring' near the bottom of Developer options."
                ],
                detail);
        }
        return new(
            "Android did not install this version of KeepTomorrow.",
            [
                "Unlock the phone and accept any install prompt shown on the screen.",
                "If another version of KeepTomorrow is already installed, uninstall it first and try again.",
                "On Xiaomi, OPPO, Realme or OnePlus phones, allow USB installation in Developer options."
            ],
            detail);
    }

    internal static SetupFailureException DeviceOwnerError(AdbReply reply)
    {
        var combined = Combine(reply);
        var detail = ShortDetail(combined);
        if (ContainsAny(combined, "already some accounts"))
        {
            return new(
                "Android says an account is preventing setup. The app is installed and the lock is off.",
                [
                    "Open Settings -> Passwords & accounts (or Accounts) on the phone and remove every Google, Samsung, Xiaomi, work, or messenger account temporarily.",
                    "If Settings already lists no accounts, wait 15 seconds on the phone's home screen and click Try again.",
                    "You can sign back into your accounts right after Strict setup finishes."
                ],
                detail);
        }
        if (ContainsAny(combined, "multiple users", "more than one user", "several users"))
        {
            return new(
                "Android found an extra user or profile on this phone.",
                [
                    "Remove any Guest user, secondary user, Work profile, Private Space, Dual Messenger, or Samsung Secure Folder.",
                    "Then click Try again."
                ],
                detail);
        }
        return new(
            "Android declined the device-owner request. KeepTomorrow is installed and the lock is off.",
            [
                "Make sure all accounts, work profiles, guest users, and Dual Messenger / Secure Folder profiles are removed temporarily.",
                "On Xiaomi / OPPO / Realme phones, enable 'USB debugging (Security settings)' or 'Disable permission monitoring' in Developer options.",
                "Check the phone screen and retry setup."
            ],
            detail);
    }

    private static string Combine(AdbReply reply) =>
        string.Join("\n", new[] { reply.Text, reply.Error }.Where(s => !string.IsNullOrWhiteSpace(s)));

    private static bool ContainsAny(string text, params string[] needles) =>
        needles.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));

    private static string? ShortDetail(string raw)
    {
        var lines = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => Regex.Replace(l.Trim(), @"[\x00-\x1F\x7F]+", " "))
            .Where(l => l.Length > 0 && !l.StartsWith("Enter pairing code:", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (lines.Count == 0) return null;
        var chosen = lines.FirstOrDefault(l => ContainsAny(l, "failed", "cannot", "unable", "error", "refused", "timed out", "not allowed", "INSTALL_FAILED"))
            ?? lines[0];
        return chosen.Length > 140 ? chosen[..137] + "..." : chosen;
    }
}
