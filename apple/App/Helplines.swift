import Foundation
import SwiftUI

struct HelplineItem: Identifiable {
    let id: String
    let name: String
    let host: String
    let url: URL
}

/// Verified, free, independent gambling support resources per UI locale. Zero tracking.
enum Helplines {
    private static let supported: Set<String> = [
        "en", "de", "da", "es", "fr", "it", "pt", "nl",
        "sv", "nb", "fi", "pl", "cs", "tr", "ru", "uk",
    ]

    private static let byLocale: [String: [(String, String, String)]] = [
        "en": [
            ("GamCare (UK)", "gamcare.org.uk", "https://www.gamcare.org.uk/"),
            ("NCPG Helpline (US)", "ncpgambling.org", "https://www.ncpgambling.org/"),
            ("Gambling Help Online (AU)", "gamblinghelponline.org.au", "https://www.gamblinghelponline.org.au/"),
        ],
        "de": [
            ("Check-dein-Spiel (BIÖG)", "check-dein-spiel.de", "https://www.check-dein-spiel.de/"),
            ("OASIS Spielersperrsystem (DE)", "rp-darmstadt.hessen.de", "https://rp-darmstadt.hessen.de/sicherheit-und-kommunales/gluecksspiel/spielersperrsystem-oasis"),
        ],
        "da": [
            ("StopSpillet", "stopspillet.dk", "https://www.stopspillet.dk/"),
            ("Center for Ludomani", "ludomani.dk", "https://ludomani.dk/"),
        ],
        "es": [
            ("FEJAR", "fejar.org", "https://fejar.org/"),
            ("JugarBien.es (DGOJ)", "jugarbien.es", "https://www.jugarbien.es/"),
        ],
        "fr": [
            ("Joueurs Info Service", "joueurs-info-service.fr", "https://www.joueurs-info-service.fr/"),
        ],
        "it": [
            ("ISS Telefono Verde Azzardo", "iss.it", "https://www.iss.it/"),
        ],
        "pt": [
            ("ICAD Linha Vida", "icad.pt", "https://www.icad.pt/"),
        ],
        "nl": [
            ("OpenOverGokken", "openovergokken.nl", "https://www.openovergokken.nl/"),
        ],
        "sv": [
            ("Stödlinjen", "stodlinjen.se", "https://www.stodlinjen.se/"),
        ],
        "nb": [
            ("Hjelpelinjen", "hjelpelinjen.no", "https://www.hjelpelinjen.no/"),
        ],
        "fi": [
            ("Peluuri", "peluuri.fi", "https://www.peluuri.fi/"),
        ],
        "pl": [
            ("Telefon Zaufania", "uzaleznieniabehawioralne.pl", "https://uzaleznieniabehawioralne.pl/"),
        ],
        "cs": [
            ("Národní linka pro odvykání", "chciodvykat.cz", "https://www.chciodvykat.cz/"),
        ],
        "tr": [
            ("YEDAM", "yedam.org.tr", "https://www.yedam.org.tr/"),
        ],
    ]

    private static let international = (
        "Gordon Moody (International)",
        "gordonmoody.org.uk",
        "https://gordonmoody.org.uk/gambling-therapy/"
    )

    static func currentLocaleCode() -> String {
        let raw = Bundle.main.preferredLocalizations.first ?? Locale.current.language.languageCode?.identifier ?? "en"
        let base = String(raw.split(whereSeparator: { $0 == "-" || $0 == "_" }).first ?? "en").lowercased()
        let mapped = base == "no" ? "nb" : base
        return supported.contains(mapped) ? mapped : "en"
    }

    static func guideURL(for code: String = currentLocaleCode()) -> URL {
        let path = code == "en"
            ? "https://keeptomorrow.app/block-gambling-sites"
            : "https://keeptomorrow.app/\(code)/block-gambling-sites"
        return URL(string: path)!
    }

    static func items(for code: String = currentLocaleCode()) -> [HelplineItem] {
        let entries = (byLocale[code] ?? []) + [international]
        return entries.compactMap { name, host, raw in
            guard let url = URL(string: raw) else { return nil }
            return HelplineItem(id: raw, name: name, host: host, url: url)
        }
    }
}

struct HelplinesView: View {
    @Environment(\.dismiss) var dismiss

    var body: some View {
        let code = Helplines.currentLocaleCode()
        let links = Helplines.items(for: code)
        let guideURL = Helplines.guideURL(for: code)

        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text("Free help and support").font(.title2.bold())
                Text("If you feel a strong urge to gamble, talking to someone can help. These free, confidential services are independent of KeepTomorrow.")
                ForEach(links) { item in
                    Link(destination: item.url) {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(item.name).fontWeight(.semibold)
                            Text(item.host).font(.caption).foregroundStyle(KTTheme.sky)
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .buttonStyle(.bordered)
                }
                Text("KeepTomorrow supplements, but does not replace, official self-exclusion registers such as OASIS, GAMSTOP, or ROFUS.")
                    .font(.caption)
                    .foregroundStyle(KTTheme.sky)
                Link(destination: guideURL) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text("Self-exclusion registers and guides").fontWeight(.semibold)
                        Text(verbatim: "keeptomorrow.app").font(.caption).foregroundStyle(KTTheme.sky)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
                .buttonStyle(.bordered)
                Text("Links open in your browser. KeepTomorrow doesn't track what you open.")
                    .font(.caption)
                    .foregroundStyle(KTTheme.sky)
                Button("Close") { dismiss() }.buttonStyle(.bordered)
            }
            .padding(24)
        }
        .background(KTTheme.morning.ignoresSafeArea())
    }
}
