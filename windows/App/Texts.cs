using System.Globalization;
using System.Text.RegularExpressions;
using KeepTomorrow.Lock;

namespace KeepTomorrow.App;

/// <summary>Wording that several pages share, localized through embedded catalogs.</summary>
internal static class Texts
{
    private const string OtherAdminsPrefix = "Make these accounts standard users first: ";
    private static readonly Regex PinMinDigitsPattern = new(@"\AThe PIN needs at least (\d+) digits\.\z", RegexOptions.CultureInvariant);

    public static string Title(Category category, CultureInfo? culture = null) => Strings.Get(category switch
    {
        Category.Crypto => "category.crypto.title",
        Category.Trading => "category.trading.title",
        _ => "category.skins.title",
    }, culture);

    public static string Description(Category category, CultureInfo? culture = null) => Strings.Get(category switch
    {
        Category.Crypto => "category.crypto.desc",
        Category.Trading => "category.trading.desc",
        _ => "category.skins.desc",
    }, culture);

    /// <summary>Within a sentence, like "crypto trading, stock and forex trading, and skin markets".</summary>
    public static string InSentence(Category[] categories, CultureInfo? culture = null)
    {
        var active = culture ?? CultureInfo.CurrentUICulture;
        string[] names = [.. categories.Select(category => Strings.Get(category switch
        {
            Category.Crypto => "category.crypto.phrase",
            Category.Trading => "category.trading.phrase",
            _ => "category.skins.phrase",
        }, active))];
        return names.Length switch
        {
            0 => "",
            1 => names[0],
            2 => Strings.Format(active, "list.two", names[0], names[1]),
            _ => Strings.Format(active, "list.final", string.Join(", ", names[..^1]), names[^1]),
        };
    }

    public static string LevelTitle(RestrictionLevel level, CultureInfo? culture = null) => Strings.Get(level switch
    {
        RestrictionLevel.Light => "level.light",
        RestrictionLevel.Standard => "level.standard",
        _ => "level.strict",
    }, culture);

    public static string LevelSummary(RestrictionLevel level, CultureInfo? culture = null) => Strings.Get(level switch
    {
        RestrictionLevel.Light => "level.summary.light",
        RestrictionLevel.Standard => "level.summary.standard",
        _ => "level.summary.strict",
    }, culture);

    /// <summary>Who or what has to agree before the lock loosens.</summary>
    public static string ApprovalBy(UnlockMode mode, CultureInfo? culture = null)
    {
        var active = culture ?? CultureInfo.CurrentUICulture;
        return mode == UnlockMode.TrustedPerson
            ? Strings.Format(active, "approval.trusted", Unlock.WaitingDays(mode))
            : Strings.Format(active, "approval.wait", Unlock.WaitingDays(mode));
    }

    public static string DaysIn(int days, CultureInfo? culture = null) =>
        Strings.Plural("days_in", days, culture);

    public static string DaysFor(int days, CultureInfo? culture = null) =>
        Strings.Plural("days_for", days, culture);

    /// <summary>Local-only streak line shown on Home while locked.</summary>
    public static string ProtectedSummary(DateTimeOffset lockedAt, DateTimeOffset now, CultureInfo? culture = null)
    {
        var active = culture ?? CultureInfo.CurrentUICulture;
        var days = (int)Math.Max(0, Math.Floor((now - lockedAt).TotalDays));
        var since = lockedAt.ToLocalTime().ToString("d", active);
        return days <= 0
            ? Strings.Format(active, "home.protected_today", since)
            : Strings.Format(active, "home.protected_for", Strings.Plural("protected.days", days, active), since);
    }

    /// <summary>For example "3 days, 4 hours", rounded up to the minute. Used after "in".</summary>
    public static string Duration(TimeSpan time, CultureInfo? culture = null)
    {
        var active = culture ?? CultureInfo.CurrentUICulture;
        var seconds = (long)Math.Ceiling(time.TotalSeconds);
        if (seconds < 60) return Strings.Plural("duration.second", seconds, active);
        var minutes = (seconds + 59) / 60;
        var days = minutes / (24 * 60);
        var hours = minutes / 60 % 24;
        if (days > 0)
        {
            var d = Strings.Plural("duration.day", days, active);
            return hours > 0 ? Strings.Format(active, "duration.join", d, Strings.Plural("duration.hour", hours, active)) : d;
        }
        if (hours > 0)
        {
            var h = Strings.Plural("duration.hour", hours, active);
            var rem = minutes % 60;
            return rem > 0 ? Strings.Format(active, "duration.join", h, Strings.Plural("duration.minute", rem, active)) : h;
        }
        return Strings.Plural("duration.minute", minutes, active);
    }

    /// <summary>Translates protection part names reported by the SYSTEM service into the user's UI language.</summary>
    public static string MissingPart(string part, CultureInfo? culture = null) => part switch
    {
        "DNS redirect" => Strings.Get("missing.dns_redirect", culture),
        "Firewall rules" => Strings.Get("missing.firewall_rules", culture),
        "Browser policies" => Strings.Get("missing.browser_policies", culture),
        _ => part,
    };

    /// <summary>Translates known service and pipe client error messages into the user's UI language.</summary>
    public static string? ServiceError(string? error, CultureInfo? culture = null)
    {
        if (error is null) return null;
        var active = culture ?? CultureInfo.CurrentUICulture;
        var key = error switch
        {
            "KeepTomorrow's service isn't answering. Please restart the PC." => "service.not_running",
            "Something other than KeepTomorrow's service answered, so nothing was sent. Please restart the PC." => "service.not_verified",
            "Unreadable request." => "service.unreadable",
            "Something went wrong. Please try again." => "service.failed",
            "Wrong PIN." => "service.wrong_pin",
            "Too many wrong tries." => "service.too_many_tries",
            "Starting the wait needs the internet, to check the date. Please connect and try again." => "service.no_server_time",
            "Not locked." => "service.not_locked",
            "Unknown command." => "service.unknown_command",
            "That email address or first name can't be used." => "service.bad_contact",
            "This needs an unlock first." => "service.needs_unlock",
            "Too many custom sites." => "service.too_many_custom_sites",
            _ => null,
        };
        if (key is not null) return Strings.Get(key, active);
        if (error.StartsWith(OtherAdminsPrefix, StringComparison.Ordinal) && error.EndsWith('.'))
        {
            var accounts = error[OtherAdminsPrefix.Length..^1];
            return Strings.Format(active, "service.other_admins", accounts);
        }
        var pinMatch = PinMinDigitsPattern.Match(error);
        if (pinMatch.Success)
        {
            return Strings.Format(active, "service.pin_min_digits", pinMatch.Groups[1].Value);
        }
        return error;
    }
}
