using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace KeepTomorrow.App;

/// <summary>
/// Loads embedded UTF-8 JSON translation catalogs (<c>i18n.&lt;lang&gt;.json</c>) for the current Windows UI language.
/// Embedded inside the main assembly so signed builds never emit unsigned satellite DLLs.
/// </summary>
internal static class Strings
{
    public static readonly string[] Locales = ["en", "de", "da", "ru"];

    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Cache = new(StringComparer.Ordinal);

    public static string ResolveLanguage(CultureInfo? culture = null)
    {
        var current = culture ?? CultureInfo.CurrentUICulture;
        while (!string.IsNullOrEmpty(current.Name))
        {
            var code = current.TwoLetterISOLanguageName.ToLowerInvariant();
            if (Array.IndexOf(Locales, code) >= 0) return code;
            if (current.Parent == current) break;
            current = current.Parent;
        }
        return "en";
    }

    public static IReadOnlyDictionary<string, string> Table(string lang) => Cache.GetOrAdd(lang, Load);

    public static string Get(string key, CultureInfo? culture = null)
    {
        var lang = ResolveLanguage(culture);
        if (Table(lang).TryGetValue(key, out var value)) return value;
        if (lang != "en" && Table("en").TryGetValue(key, out var fallback)) return fallback;
        return key;
    }

    public static string Format(string key, params object[] args) =>
        Format(CultureInfo.CurrentUICulture, key, args);

    public static string Format(CultureInfo culture, string key, params object[] args) =>
        string.Format(culture, Get(key, culture), args);

    public static string Plural(string key, long count, CultureInfo? culture = null)
    {
        var active = culture ?? CultureInfo.CurrentUICulture;
        var lang = ResolveLanguage(active);
        var category = PluralCategory(lang, count);
        var table = Table(lang);
        if (!table.TryGetValue($"{key}_{category}", out var template)
            && !table.TryGetValue($"{key}_other", out template)
            && !Table("en").TryGetValue($"{key}_{PluralCategory("en", count)}", out template)
            && !Table("en").TryGetValue($"{key}_other", out template))
        {
            template = key;
        }
        return string.Format(active, template, count);
    }

    /// <summary>CLDR integer cardinal plural category for supported languages.</summary>
    public static string PluralCategory(string lang, long n)
    {
        var abs = n == long.MinValue ? long.MaxValue : Math.Abs(n);
        if (lang == "ru")
        {
            var mod10 = abs % 10;
            var mod100 = abs % 100;
            if (mod10 == 1 && mod100 != 11) return "one";
            if (mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14) return "few";
            if (mod10 == 0 || mod10 is >= 5 and <= 9 || mod100 is >= 11 and <= 14) return "many";
            return "other";
        }
        return abs == 1 ? "one" : "other";
    }

    private static IReadOnlyDictionary<string, string> Load(string lang)
    {
        using var stream = typeof(Strings).Assembly.GetManifestResourceStream($"i18n.{lang}.json")
            ?? throw new InvalidOperationException($"Missing embedded localization resource i18n.{lang}.json.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException($"Invalid localization catalog i18n.{lang}.json.");
    }
}
