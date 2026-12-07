using KeepTomorrow.Lock;

namespace KeepTomorrow.App;

/// <summary>Wording that several pages share. The same as in the Android app.</summary>
internal static class Texts
{
    public static string Title(Category category) => category switch
    {
        Category.Crypto => "Crypto trading",
        Category.Trading => "Stock, CFD and forex trading",
        _ => "Skin trading markets",
    };

    public static string Description(Category category) => category switch
    {
        Category.Crypto => "Exchanges, trading apps and memecoin sites.",
        Category.Trading => "Brokers, CFD and forex platforms, prop-trading challenges.",
        _ => "Marketplaces for game skins. Steam itself stays allowed.",
    };

    /// <summary>Within a sentence, like "crypto trading, stock and forex trading, and skin markets".</summary>
    public static string InSentence(Category[] categories)
    {
        string[] names = [.. categories.Select(category => category switch
        {
            Category.Crypto => "crypto trading",
            Category.Trading => "stock and forex trading",
            _ => "skin markets",
        })];
        return names.Length > 2 ? $"{string.Join(", ", names[..^1])}, and {names[^1]}" : string.Join(" and ", names);
    }

    public static string LevelTitle(RestrictionLevel level) => level switch
    {
        RestrictionLevel.Light => "Light",
        RestrictionLevel.Standard => "Standard",
        _ => "Strict",
    };

    public static string LevelSummary(RestrictionLevel level) => level switch
    {
        RestrictionLevel.Light => "Blocks gambling sites on this PC. Keep your admin rights and switch off or uninstall anytime.",
        RestrictionLevel.Standard => "Blocks gambling sites and bypass apps with a PIN or waiting period, while keeping your Windows admin rights.",
        _ => "Full lock. Your Windows account becomes a standard user so KeepTomorrow cannot be stopped or uninstalled on impulse.",
    };

    /// <summary>Who or what has to agree before the lock loosens.</summary>
    public static string ApprovalBy(UnlockMode mode) => mode == UnlockMode.TrustedPerson
        ? $"your trusted person's PIN, or a {Unlock.WaitingDays(mode)}-day wait if you can't reach them"
        : $"a {Unlock.WaitingDays(mode)}-day wait after you ask";

    /// <summary>For example "3 days, 4 hours", rounded up to the minute.</summary>
    public static string Duration(TimeSpan time)
    {
        var seconds = (long)Math.Ceiling(time.TotalSeconds);
        if (seconds < 60) return Count(seconds, "second");
        var minutes = (seconds + 59) / 60;
        var days = minutes / (24 * 60);
        var hours = minutes / 60 % 24;
        return days > 0 ? Count(days, "day") + (hours > 0 ? ", " + Count(hours, "hour") : "")
            : hours > 0 ? Count(hours, "hour") + (minutes % 60 > 0 ? ", " + Count(minutes % 60, "minute") : "")
            : Count(minutes, "minute");
    }

    private static string Count(long n, string unit) => n == 1 ? $"1 {unit}" : $"{n} {unit}s";
}
