using System.Globalization;
using System.Text.RegularExpressions;

namespace KeepTomorrow.PhoneSetup;

internal enum PhoneManagement { Unknown, None, Other, KeepTomorrow }

internal static class PhoneInspection
{
    private const string FullAdmin = PhoneBridge.Package + "/app.keeptomorrow.lock.AdminReceiver";
    private static bool OurAdmin(string name) => name is PhoneBridge.Admin or FullAdmin;
    private static Match Find(string text, string pattern) => Regex.Match(text, pattern, RegexOptions.Multiline | RegexOptions.CultureInvariant);

    internal static PhoneChecks Read(string sdk, bool wireless, string current, string users, string accounts, string policy, string vpn)
    {
        int? api = Number(sdk);
        var supported = wireless ? 30 : 29;
        var profile = Users(users);
        int? user = Number(current), count = AccountCount(accounts);
        var management = Management(policy);
        bool? vpnCompatible = vpn.Trim() switch
        {
            "null" or PhoneBridge.Package => true,
            var value when Regex.IsMatch(value, @"\A[A-Za-z][\w]*(?:\.[\w]+)+\z") => false,
            _ => null
        };
        var canPrepareAccounts = api >= supported && user == 0 && profile.Main == true && profile.Count == 1
            && management == PhoneManagement.None && vpnCompatible == true;
        PhoneCheck[] items =
        [
            new("Android version", api is null ? null : api >= supported, api is null ? "Could not read the Android version."
                : api >= supported ? "Your Android version supports this connection." : wireless ? "Wireless setup needs Android 11 or later." : "Setup needs Android 10 or later."),
            new("Personal main user", user is null || profile.Main is null ? null : user == 0 && profile.Main.Value,
                user is null || profile.Main is null ? "Could not verify the current user." : user == 0 && profile.Main.Value ? "The main personal user is active." : "Switch to the main personal user."),
            new("Users and profiles", profile.Count is null ? null : profile.Count == 1, profile.Count switch
                { null => "Could not read the profile list.", 1 => "Only the main user is present.", _ => "Extra users or profiles are present." }),
            management == PhoneManagement.KeepTomorrow
                ? new("Account requirement", true, "KeepTomorrow is already the owner. You can keep your accounts.")
                : new("Main-user accounts", count is null ? null : count == 0, count switch
                    {
                        null => "Could not read the account count.",
                        0 => "Android lists no accounts for the main user.",
                        _ => (count == 1 ? "One account is present." : $"{count} accounts are present.") +
                            (canPrepareAccounts
                                ? " Back up or sync your data and check that you can sign in again. In Settings → Passwords & accounts, remove the accounts from this phone. You can sign back in after setup."
                                : " Keep your accounts in place while other requirements are unmet.")
                    }),
            new("Device management", management == PhoneManagement.Unknown ? null : management != PhoneManagement.Other, management switch
                {
                    PhoneManagement.None => "No existing manager was found.",
                    PhoneManagement.KeepTomorrow => "KeepTomorrow is already the device owner.",
                    PhoneManagement.Other => "Another manager or active device admin is present. Setup must stop.",
                    _ => "Could not verify device management."
                }),
            new("Always-on VPN", vpnCompatible, vpnCompatible switch
                {
                    true => "No other always-on VPN is configured.",
                    false => "Another always-on VPN is protecting this phone. Leave it in place.",
                    _ => "Could not verify the phone’s always-on VPN setting."
                })
        ];
        return new(items.All(i => i.Passed == true), management == PhoneManagement.KeepTomorrow, items);
    }

    private static int? Number(string value) =>
        int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static (bool? Main, int? Count) Users(string output)
    {
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 2 || lines[0] != "Users:") return (null, null);
        bool? main = null;
        foreach (var line in lines.Skip(1))
        {
            var user = Find(line, @"^UserInfo\{(\d+):.*:([0-9a-fA-F]+)\}(?:\s+running)?$");
            if (!user.Success || !uint.TryParse(user.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var flags))
                return (null, null);
            if (user.Groups[1].Value == "0")
                main = (flags & (0x0001 | 0x4000)) != 0; // FLAG_PRIMARY on older phones, FLAG_MAIN on newer ones.
        }
        return (main, lines.Length - 1);
    }

    private static int? AccountCount(string output)
    {
        var main = Find(output, @"^[ \t]*User UserInfo\{0:[^\r\n]*\}:?[ \t]*\r?\n[ \t]*Accounts: ([0-9]+)[ \t]*\r?$");
        return main.Success ? Number(main.Groups[1].Value) : null;
    }

    internal static PhoneManagement Management(string output)
    {
        if (!Find(output, @"^[ \t]*Current Device Policy Manager state:[ \t]*\r?$").Success)
            return PhoneManagement.Unknown;
        if (Find(output, @"^[ \t]*(Profile Owner\b|Removing Device Admins\b)").Success)
            return PhoneManagement.Other;
        var admins = Find(output, @"^[ \t]*Enabled Device Admins \(User 0(?:,[^\r\n)]+)?\):[ \t]*\r?\n(?<list>[\s\S]*?)^[ \t]*mPasswordOwner=-?\d+[ \t]*\r?$");
        if (!admins.Success) return PhoneManagement.Unknown;
        var list = admins.Groups["list"].Value;
        var entries = Regex.Matches(list, @"(?m)^[ \t]*([\w.$]+/[\w.$]+):[ \t]*\r?$");
        if (entries.Any(m => !OurAdmin(m.Groups[1].Value))) return PhoneManagement.Other;
        if (entries.Count == 0 && !string.IsNullOrWhiteSpace(list)) return PhoneManagement.Unknown;
        if (!Find(output, @"^[ \t]*Device Owner:[ \t]*\r?$").Success)
            return PhoneManagement.None;
        var owner = Find(output, @"^[ \t]*Device Owner:[ \t]*\r?\n[ \t]*admin=ComponentInfo\{([^}]+)\}[^\r\n]*\r?\n(?:[ \t]+[^\r\n]*\r?\n){0,12}?[ \t]*User ID: (\d+)[ \t]*\r?$");
        if (!owner.Success) return PhoneManagement.Unknown;
        if (owner.Groups[2].Value != "0" || !OurAdmin(owner.Groups[1].Value)) return PhoneManagement.Other;
        return entries.Count == 1 ? PhoneManagement.KeepTomorrow : PhoneManagement.Unknown;
    }
}
