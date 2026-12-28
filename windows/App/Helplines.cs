using System.Diagnostics;

namespace KeepTomorrow.App;

internal sealed record Helpline(string Name, string Host, string Url);

/// <summary>Verified, free, independent gambling support resources per UI locale. Zero tracking.</summary>
internal static class Helplines
{
    private static readonly Dictionary<string, Helpline[]> ByLocale = new(StringComparer.Ordinal)
    {
        ["en"] =
        [
            new("GamCare (UK)", "gamcare.org.uk", "https://www.gamcare.org.uk/"),
            new("NCPG Helpline (US)", "ncpgambling.org", "https://www.ncpgambling.org/"),
            new("Gambling Help Online (AU)", "gamblinghelponline.org.au", "https://www.gamblinghelponline.org.au/"),
        ],
        ["de"] =
        [
            new("Check-dein-Spiel (BIÖG)", "check-dein-spiel.de", "https://www.check-dein-spiel.de/"),
            new("OASIS Spielersperrsystem (DE)", "rp-darmstadt.hessen.de", "https://rp-darmstadt.hessen.de/sicherheit-und-kommunales/gluecksspiel/spielersperrsystem-oasis"),
        ],
        ["da"] =
        [
            new("StopSpillet", "stopspillet.dk", "https://www.stopspillet.dk/"),
            new("Center for Ludomani", "ludomani.dk", "https://ludomani.dk/"),
        ],
        ["es"] =
        [
            new("FEJAR", "fejar.org", "https://fejar.org/"),
            new("JugarBien.es (DGOJ)", "jugarbien.es", "https://www.jugarbien.es/"),
        ],
        ["fr"] = [new("Joueurs Info Service", "joueurs-info-service.fr", "https://www.joueurs-info-service.fr/")],
        ["it"] = [new("ISS Telefono Verde Azzardo", "iss.it", "https://www.iss.it/")],
        ["pt"] = [new("ICAD Linha Vida", "icad.pt", "https://www.icad.pt/")],
        ["nl"] = [new("OpenOverGokken", "openovergokken.nl", "https://www.openovergokken.nl/")],
        ["sv"] = [new("Stödlinjen", "stodlinjen.se", "https://www.stodlinjen.se/")],
        ["nb"] = [new("Hjelpelinjen", "hjelpelinjen.no", "https://www.hjelpelinjen.no/")],
        ["fi"] = [new("Peluuri", "peluuri.fi", "https://www.peluuri.fi/")],
        ["pl"] = [new("Telefon Zaufania", "uzaleznieniabehawioralne.pl", "https://uzaleznieniabehawioralne.pl/")],
        ["cs"] = [new("Národní linka pro odvykání", "chciodvykat.cz", "https://www.chciodvykat.cz/")],
        ["tr"] = [new("YEDAM", "yedam.org.tr", "https://www.yedam.org.tr/")],
    };

    private static readonly Helpline International = new(
        "Gordon Moody (International)",
        "gordonmoody.org.uk",
        "https://gordonmoody.org.uk/gambling-therapy/");

    public static string GuideUrl(string localeCode)
    {
        var code = Strings.NormalizeCode(localeCode);
        return code == "en"
            ? "https://keeptomorrow.app/block-gambling-sites"
            : $"https://keeptomorrow.app/{code}/block-gambling-sites";
    }

    public static Helpline[] ForLocale(string localeCode)
    {
        var code = Strings.NormalizeCode(localeCode);
        return ByLocale.TryGetValue(code, out var local) ? [.. local, International] : [International];
    }

    public static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return;
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Browser launch failed; ignore rather than crashing the UI.
        }
    }
}
