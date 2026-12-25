using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using KeepTomorrow.App;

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
            throw new InvalidOperationException(Strings.Get("bridge.bad_code"));
        var reply = await run(["pair", address.ToString()], ct, input: code);
        if (!reply.Ok || !reply.Text.Contains("Successfully paired to ", StringComparison.Ordinal))
            throw PairingError(reply);
        pairedPhone = address;
    }

    public async Task ConnectAsync(string address, CancellationToken ct)
    {
        var endpoint = Endpoint(address);
        if (!endpoint.Address.Equals(pairedPhone?.Address))
            throw new InvalidOperationException(Strings.Get("bridge.same_phone"));
        if (endpoint.Equals(pairedPhone))
            throw new InvalidOperationException(Strings.Get("bridge.wrong_port"));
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
            throw new InvalidOperationException(Strings.Get("bridge.bad_endpoint"));
        return endpoint;
    }

    public async Task<IReadOnlyList<PhoneDevice>> DevicesAsync(CancellationToken ct)
    {
        var reply = await run(["devices", "-l"], ct);
        if (!reply.Ok || !reply.Text.StartsWith("List of devices attached", StringComparison.Ordinal))
            throw new InvalidOperationException(Strings.Get("bridge.devices_unreadable"));
        var devices = new List<PhoneDevice>();
        foreach (var line in reply.Text.Split('\n').Skip(1))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            string? Field(string key) => parts.FirstOrDefault(p => p.StartsWith(key + ":", StringComparison.Ordinal))?[(key.Length + 1)..];
            long.TryParse(Field("transport_id"), NumberStyles.None, CultureInfo.InvariantCulture, out var transport);
            devices.Add(new(parts[0], Field("model")?.Replace('_', ' ') ?? Strings.Get("common.android_device"), parts[1], transport));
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
        throw new InvalidOperationException(Strings.Get("bridge.phone_changed"));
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
        progress?.Report(Strings.Get("bridge.progress_recheck"));
        var checks = await InspectAsync(device, ct);
        if (!checks.Eligible)
            throw new InvalidOperationException(Strings.Get("bridge.not_ready"));
        if (!checks.AlreadyOwner && !allowEnrollment)
            throw new InvalidOperationException(Strings.Get("bridge.no_longer_owner"));
        if (!File.Exists(apkPath)) throw new InvalidOperationException(Strings.Get("bridge.apk_missing"));
        using var file = File.OpenRead(apkPath); // Keep the checked bytes in place while adb reads them.
        var localHash = Convert.ToHexString(await SHA256.HashDataAsync(file, ct));
        if (!localHash.Equals(apkHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(Strings.Get("bridge.apk_mismatch"));

        await CheckTarget(device, ct);
        if (!checks.AlreadyOwner)
        {
            progress?.Report(Strings.Get("bridge.progress_install"));
            var install = await OnPhone(device, ["install", "-r", "--user", "0", Path.GetFullPath(apkPath)], ct, 180);
            if (!install.Ok || !Regex.IsMatch(install.Text, @"(?m)^Success\s*$"))
                throw InstallError(install);
        }
        var path = await OnPhone(device, ["shell", "pm path --user 0 " + Package], ct);
        var installed = Regex.Match(path.Text.Trim(), @"\Apackage:(/[A-Za-z0-9._/~+=-]+/base\.apk)\z");
        if (!path.Ok || !installed.Success)
            throw new InvalidOperationException(Strings.Get("bridge.not_confirmed_installed"));

        progress?.Report(Strings.Get("bridge.progress_verify_apk"));
        var digest = await OnPhone(device, ["shell", "sha256sum " + installed.Groups[1].Value], ct);
        if (!digest.Ok || !SetupDownloads.MatchesInstalledApp(digest.Text, apkHash, checks.AlreadyOwner))
            throw new InvalidOperationException(Strings.Get("bridge.installed_unverified"));
        if (!checks.AlreadyOwner)
        {
            progress?.Report(Strings.Get("bridge.progress_set_owner"));
            checks = await InspectAsync(device, ct);
            if (!checks.Eligible) throw new InvalidOperationException(Strings.Get("bridge.setup_changed"));
            if (!checks.AlreadyOwner)
            {
                var set = await OnPhone(device, ["shell", "dpm set-device-owner --user 0 " + Admin + " 2>&1"], ct, 60);
                if (!set.Ok || !set.Text.Contains("Success:", StringComparison.Ordinal))
                    throw DeviceOwnerError(set);
            }
        }
        progress?.Report(Strings.Get("bridge.progress_verify_owner"));
        await CheckTarget(device, ct);
        var owner = await OnPhone(device, ["shell", "dumpsys device_policy"], ct);
        if (!owner.Ok || PhoneInspection.Management(owner.Text) != PhoneManagement.KeepTomorrow)
            throw new InvalidOperationException(Strings.Get("bridge.owner_unconfirmed"));
        progress?.Report(Strings.Get("bridge.progress_open"));
        await CheckTarget(device, ct);
        var open = await OnPhone(device, ["shell", "am start -W --user 0 -n " + Package + "/.MainActivity"], ct, 45);
        if (!open.Ok || !Regex.IsMatch(open.Text, @"(?m)^Status: ok\s*$"))
            throw new InvalidOperationException(Strings.Get("bridge.open_manual"));
    }

    internal static SetupFailureException PairingError(AdbReply reply)
    {
        var combined = Combine(reply);
        var detail = ShortDetail(combined);
        if (ContainsAny(combined, "10061", "connection refused", "actively refused"))
        {
            return new(
                Strings.Get("err.pair_refused"),
                [
                    Strings.Get("err.pair_refused_h1"),
                    Strings.Get("err.pair_refused_h2"),
                    Strings.Get("err.pair_refused_h3"),
                ],
                detail,
                suggestUsb: true);
        }
        if (ContainsAny(combined, "10060", "timed out", "unreachable", "no route", "cannot connect", "unable to connect", "failed to connect"))
        {
            return new(
                Strings.Get("err.pair_unreachable"),
                [
                    Strings.Get("err.pair_unreachable_h1"),
                    Strings.Get("err.pair_unreachable_h2"),
                    Strings.Get("err.pair_unreachable_h3"),
                    Strings.Get("err.pair_unreachable_h4"),
                ],
                detail,
                suggestUsb: true);
        }
        return new(
            Strings.Get("err.pair_generic"),
            [
                Strings.Get("err.pair_generic_h1"),
                Strings.Get("err.pair_generic_h2"),
                Strings.Get("err.pair_generic_h3"),
                Strings.Get("err.pair_generic_h4"),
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
                Strings.Get("err.connect_refused"),
                [
                    Strings.Get("err.connect_refused_h1"),
                    Strings.Get("err.connect_refused_h2"),
                ],
                detail,
                suggestUsb: true);
        }
        return new(
            Strings.Get("err.connect_generic"),
            [
                Strings.Get("err.connect_generic_h1"),
                Strings.Get("err.connect_generic_h2"),
                Strings.Get("err.connect_generic_h3"),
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
                Strings.Get("err.install_incompat"),
                [
                    Strings.Get("err.install_incompat_h1"),
                    Strings.Get("err.install_incompat_h2"),
                ],
                detail);
        }
        if (ContainsAny(combined, "INSTALL_FAILED_USER_RESTRICTED", "INSTALL_CANCELED_BY_USER"))
        {
            return new(
                Strings.Get("err.install_restricted"),
                [
                    Strings.Get("err.install_restricted_h1"),
                    Strings.Get("err.install_restricted_h2"),
                    Strings.Get("err.install_restricted_h3"),
                ],
                detail);
        }
        return new(
            Strings.Get("err.install_generic"),
            [
                Strings.Get("err.install_generic_h1"),
                Strings.Get("err.install_generic_h2"),
                Strings.Get("err.install_generic_h3"),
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
                Strings.Get("err.owner_accounts"),
                [
                    Strings.Get("err.owner_accounts_h1"),
                    Strings.Get("err.owner_accounts_h2"),
                    Strings.Get("err.owner_accounts_h3"),
                ],
                detail);
        }
        if (ContainsAny(combined, "multiple users", "more than one user", "several users"))
        {
            return new(
                Strings.Get("err.owner_users"),
                [
                    Strings.Get("err.owner_users_h1"),
                    Strings.Get("err.owner_users_h2"),
                ],
                detail);
        }
        return new(
            Strings.Get("err.owner_generic"),
            [
                Strings.Get("err.owner_generic_h1"),
                Strings.Get("err.owner_generic_h2"),
                Strings.Get("err.owner_generic_h3"),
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
