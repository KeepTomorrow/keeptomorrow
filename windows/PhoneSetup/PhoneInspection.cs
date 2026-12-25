using System.Globalization;
using System.Text.RegularExpressions;
using KeepTomorrow.App;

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
            new(Strings.Get("check.android.label"), api is null ? null : api >= supported, Strings.Get(api is null ? "check.android.unknown"
                : api >= supported ? "check.android.ok" : wireless ? "check.android.need_wifi" : "check.android.need_usb")),
            new(Strings.Get("check.user.label"), user is null || profile.Main is null ? null : user == 0 && profile.Main.Value,
                Strings.Get(user is null || profile.Main is null ? "check.user.unknown" : user == 0 && profile.Main.Value ? "check.user.ok" : "check.user.switch")),
            new(Strings.Get("check.profiles.label"), profile.Count is null ? null : profile.Count == 1, Strings.Get(profile.Count switch
                { null => "check.profiles.unknown", 1 => "check.profiles.ok", _ => "check.profiles.extra" })),
            management == PhoneManagement.KeepTomorrow
                ? new(Strings.Get("check.accounts.owner_label"), true, Strings.Get("check.accounts.owner_ok"))
                : new(Strings.Get("check.accounts.label"), count is null ? null : count == 0, count switch
                    {
                        null => Strings.Get("check.accounts.unknown"),
                        0 => Strings.Get("check.accounts.none"),
                        { } n => Strings.Format(canPrepareAccounts ? "check.accounts.remove_guidance" : "check.accounts.keep_guidance",
                            Strings.Plural("check.accounts.count", n))
                    }),
            new(Strings.Get("check.management.label"), management == PhoneManagement.Unknown ? null : management != PhoneManagement.Other, Strings.Get(management switch
                {
                    PhoneManagement.None => "check.management.none",
                    PhoneManagement.KeepTomorrow => "check.management.ours",
                    PhoneManagement.Other => "check.management.other",
                    _ => "check.management.unknown"
                })),
            new(Strings.Get("check.vpn.label"), vpnCompatible, Strings.Get(vpnCompatible switch
                {
                    true => "check.vpn.none",
                    false => "check.vpn.other",
                    _ => "check.vpn.unknown"
                }))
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
