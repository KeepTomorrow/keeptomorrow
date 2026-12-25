extern alias AppAssembly;

using System.Globalization;
using System.Text.RegularExpressions;
using KeepTomorrow.PhoneSetup;
using AppStrings = AppAssembly::KeepTomorrow.App.Strings;
using AppTexts = AppAssembly::KeepTomorrow.App.Texts;
using AppTheme = AppAssembly::KeepTomorrow.App.Theme;
using SetupStrings = KeepTomorrow.App.Strings;

namespace KeepTomorrow.Tests;

public sealed class LocalizationTests
{
    private static readonly Regex PlaceholderPattern = new(@"\{(\d+)\}", RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, Regex[]> ForbiddenByLocale = new(StringComparer.Ordinal)
    {
        ["en"] =
        [
            new(@"\b(?:treatment|therap(?:y|eutic)|cure|cures|relapse\s+prevention|medical\s+device)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        ],
        ["de"] =
        [
            new(@"\b(?:therapie(?:n|ren)?|therapeutisch\w*|behandlung(?:en)?|heilung|heilt|rückfallprävention|medizinprodukt\w*)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        ],
        ["da"] =
        [
            new(@"\b(?:terapi\w*|behandling(?:er|en)?|helbred\w*|tilbagefaldsforebyggelse|medicinsk\s+udstyr)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        ],
        ["ru"] =
        [
            new(@"(?<!\p{L})(?:лечени\p{L}*|терапи\p{L}*|терапевтич\p{L}*|излечени\p{L}*|исцелени\p{L}*|медицинск\p{L}*\s+издели\p{L}*|профилактик\p{L}*\s+рецидив\p{L}*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        ],
    };

    public static IEnumerable<object[]> Catalogs()
    {
        yield return ["App", (Func<string, IReadOnlyDictionary<string, string>>)AppStrings.Table, AppStrings.Locales];
        yield return ["PhoneSetup", (Func<string, IReadOnlyDictionary<string, string>>)SetupStrings.Table, SetupStrings.Locales];
    }

    [Theory]
    [MemberData(nameof(Catalogs))]
    public void AllLocalesHaveCompleteCleanCatalogs(string name, Func<string, IReadOnlyDictionary<string, string>> getTable, string[] locales)
    {
        var english = getTable("en");
        Assert.NotEmpty(english);

        var (enPlain, enPlurals) = PartitionKeys(english);
        foreach (var lang in locales)
        {
            var table = getTable(lang);
            var (plain, plurals) = PartitionKeys(table);

            Assert.True(enPlain.SetEquals(plain), $"{name} ({lang}) non-plural key mismatch: missing=[{string.Join(", ", enPlain.Except(plain))}], extra=[{string.Join(", ", plain.Except(enPlain))}]");
            Assert.True(enPlurals.SetEquals(plurals), $"{name} ({lang}) plural stem mismatch: missing=[{string.Join(", ", enPlurals.Except(plurals))}], extra=[{string.Join(", ", plurals.Except(enPlurals))}]");

            string[] requiredCategories = lang == "ru" ? ["one", "few", "many", "other"] : ["one", "other"];
            foreach (var stem in enPlurals)
            {
                foreach (var category in requiredCategories)
                {
                    Assert.True(table.ContainsKey($"{stem}_{category}"), $"{name} ({lang}) missing plural key {stem}_{category}");
                }
            }

            foreach (var (key, value) in table)
            {
                Assert.False(string.IsNullOrWhiteSpace(value), $"{name} ({lang}) empty value for {key}");
                Assert.DoesNotContain('\u2014', value); // Never use em dashes in user-facing text.

                foreach (var forbidden in ForbiddenByLocale[lang])
                {
                    Assert.False(forbidden.IsMatch(value), $"{name} ({lang}) forbidden medical claim in {key}: {value}");
                }

                if (enPlain.Contains(key))
                {
                    var expectedPlaceholders = Placeholders(english[key]);
                    var actualPlaceholders = Placeholders(value);
                    Assert.True(expectedPlaceholders.SetEquals(actualPlaceholders),
                        $"{name} ({lang}) placeholder mismatch in {key}: expected [{string.Join(", ", expectedPlaceholders)}], got [{string.Join(", ", actualPlaceholders)}]");
                }
                else
                {
                    // Plural entries receive only {0} (optional in _one like "One account is present.").
                    var actualPlaceholders = Placeholders(value);
                    Assert.True(actualPlaceholders.IsSubsetOf(["0"]),
                        $"{name} ({lang}) unexpected placeholder in plural {key}: [{string.Join(", ", actualPlaceholders)}]");
                }
            }
        }
    }

    [Fact]
    public void ResolvesRegionalAndUnsupportedCultures()
    {
        Assert.Equal("en", AppStrings.ResolveLanguage(CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("de", AppStrings.ResolveLanguage(CultureInfo.GetCultureInfo("de-AT")));
        Assert.Equal("da", AppStrings.ResolveLanguage(CultureInfo.GetCultureInfo("da-DK")));
        Assert.Equal("ru", AppStrings.ResolveLanguage(CultureInfo.GetCultureInfo("ru-RU")));
        Assert.Equal("en", AppStrings.ResolveLanguage(CultureInfo.GetCultureInfo("ja-JP")));
    }

    [Fact]
    public void BundledFontsFallBackForNonWesternScripts()
    {
        Assert.True(AppTheme.UsesBundledFonts(CultureInfo.GetCultureInfo("en-US")));
        Assert.True(AppTheme.UsesBundledFonts(CultureInfo.GetCultureInfo("de-DE")));
        Assert.True(AppTheme.UsesBundledFonts(CultureInfo.GetCultureInfo("da-DK")));
        Assert.False(AppTheme.UsesBundledFonts(CultureInfo.GetCultureInfo("ru-RU")));
        Assert.False(AppTheme.UsesBundledFonts(CultureInfo.GetCultureInfo("uk-UA")));
        Assert.False(AppTheme.UsesBundledFonts(CultureInfo.GetCultureInfo("pl-PL")));
    }

    [Fact]
    public void FormatsDurationsWithNativePluralsAndGrammar()
    {
        var en = CultureInfo.GetCultureInfo("en");
        var de = CultureInfo.GetCultureInfo("de");
        var da = CultureInfo.GetCultureInfo("da");
        var ru = CultureInfo.GetCultureInfo("ru");

        Assert.Equal("1 second", AppTexts.Duration(TimeSpan.FromSeconds(1), en));
        Assert.Equal("5 seconds", AppTexts.Duration(TimeSpan.FromSeconds(5), en));
        Assert.Equal("3 days, 4 hours", AppTexts.Duration(TimeSpan.FromDays(3) + TimeSpan.FromHours(4), en));

        // German dative (used after "in"): 1 Tag / 3 Tagen, 1 Stunde / 4 Stunden.
        Assert.Equal("1 Tag", AppTexts.Duration(TimeSpan.FromDays(1), de));
        Assert.Equal("3 Tagen, 4 Stunden", AppTexts.Duration(TimeSpan.FromDays(3) + TimeSpan.FromHours(4), de));
        Assert.Equal("1 Sekunde", AppTexts.Duration(TimeSpan.FromSeconds(1), de));

        // Danish.
        Assert.Equal("1 dag", AppTexts.Duration(TimeSpan.FromDays(1), da));
        Assert.Equal("3 dage, 4 timer", AppTexts.Duration(TimeSpan.FromDays(3) + TimeSpan.FromHours(4), da));

        // Russian accusative after "через" with full one/few/many CLDR plurals.
        Assert.Equal("1 секунду", AppTexts.Duration(TimeSpan.FromSeconds(1), ru));
        Assert.Equal("2 секунды", AppTexts.Duration(TimeSpan.FromSeconds(2), ru));
        Assert.Equal("5 секунд", AppTexts.Duration(TimeSpan.FromSeconds(5), ru));
        Assert.Equal("11 секунд", AppTexts.Duration(TimeSpan.FromSeconds(11), ru));
        Assert.Equal("21 секунду", AppTexts.Duration(TimeSpan.FromSeconds(21), ru));
        Assert.Equal("1 минуту", AppTexts.Duration(TimeSpan.FromMinutes(1), ru));
        Assert.Equal("3 минуты", AppTexts.Duration(TimeSpan.FromMinutes(3), ru));
        Assert.Equal("5 минут", AppTexts.Duration(TimeSpan.FromMinutes(5), ru));
        Assert.Equal("1 день, 1 час", AppTexts.Duration(TimeSpan.FromDays(1) + TimeSpan.FromHours(1), ru));
        Assert.Equal("3 дня, 4 часа", AppTexts.Duration(TimeSpan.FromDays(3) + TimeSpan.FromHours(4), ru));
        Assert.Equal("5 дней, 12 часов", AppTexts.Duration(TimeSpan.FromDays(5) + TimeSpan.FromHours(12), ru));
        Assert.Equal("21 день, 22 часа", AppTexts.Duration(TimeSpan.FromDays(21) + TimeSpan.FromHours(22), ru));
    }

    [Fact]
    public void FormatsCategorySentencesAndServiceErrorsPerLocale()
    {
        var all = new[] { Category.Crypto, Category.Trading, Category.Skins };
        Assert.Equal("crypto trading, stock and forex trading, and skin markets", AppTexts.InSentence(all, CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Kryptohandel, Aktien- und Forex-Handel und Skin-Marktplätze", AppTexts.InSentence(all, CultureInfo.GetCultureInfo("de")));
        Assert.Equal("kryptohandel, aktie- og valutahandel og skin-markeder", AppTexts.InSentence(all, CultureInfo.GetCultureInfo("da")));
        Assert.Equal("криптоторговлю, торговлю акциями и форекс и площадки торговли скинами", AppTexts.InSentence(all, CultureInfo.GetCultureInfo("ru")));

        Assert.Equal("Falsche PIN.", AppTexts.ServiceError("Wrong PIN.", CultureInfo.GetCultureInfo("de")));
        Assert.Equal("Forkert PIN-kode.", AppTexts.ServiceError("Wrong PIN.", CultureInfo.GetCultureInfo("da")));
        Assert.Equal("Неверный ПИН-код.", AppTexts.ServiceError("Wrong PIN.", CultureInfo.GetCultureInfo("ru")));

        Assert.Equal(
            "Mache diese Konten zuerst zu Standardbenutzern: Alice, Bob.",
            AppTexts.ServiceError("Make these accounts standard users first: Alice, Bob.", CultureInfo.GetCultureInfo("de")));
        Assert.Equal(
            "ПИН-код должен содержать не менее 4 цифр.",
            AppTexts.ServiceError("The PIN needs at least 4 digits.", CultureInfo.GetCultureInfo("ru")));
        Assert.Equal("DNS-omdirigering", AppTexts.MissingPart("DNS redirect", CultureInfo.GetCultureInfo("da")));
    }

    [Fact]
    public void PhoneInspectionLocalizesLabelsAndRussianAccountPlurals()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            const string users = "Users:\n    UserInfo{0:Owner:4c13} running\n";
            const string policy = """
                Current Device Policy Manager state:
                  Enabled Device Admins (User 0, provisioningState: 0):

                    mPasswordOwner=-1
                  Device Owner Type: -1
                """;

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
            var one = PhoneInspection.Read("33", true, "0", users, "User UserInfo{0:Owner:4c13}:\n  Accounts: 1\n", policy, "null");
            var two = PhoneInspection.Read("33", true, "0", users, "User UserInfo{0:Owner:4c13}:\n  Accounts: 2\n", policy, "null");
            var five = PhoneInspection.Read("33", true, "0", users, "User UserInfo{0:Owner:4c13}:\n  Accounts: 5\n", policy, "null");

            Assert.Contains(one.Items, i => i.Label == "Версия Android");
            Assert.Contains(one.Items, i => i.Detail.StartsWith("Найдена 1 учётная запись.", StringComparison.Ordinal));
            Assert.Contains(two.Items, i => i.Detail.StartsWith("Найдены 2 учётные записи.", StringComparison.Ordinal));
            Assert.Contains(five.Items, i => i.Detail.StartsWith("Найдено 5 учётных записей.", StringComparison.Ordinal));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static (HashSet<string> Plain, HashSet<string> Plurals) PartitionKeys(IReadOnlyDictionary<string, string> table)
    {
        var plain = new HashSet<string>(StringComparer.Ordinal);
        var plurals = new HashSet<string>(StringComparer.Ordinal);
        string[] suffixes = ["_one", "_few", "_many", "_other"];
        foreach (var key in table.Keys)
        {
            var matched = suffixes.FirstOrDefault(s => key.EndsWith(s, StringComparison.Ordinal));
            if (matched is not null) plurals.Add(key[..^matched.Length]);
            else plain.Add(key);
        }
        return (plain, plurals);
    }

    private static HashSet<string> Placeholders(string value) =>
        [.. PlaceholderPattern.Matches(value).Select(m => m.Groups[1].Value)];
}
