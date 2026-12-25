import KeepTomorrowCore
import SwiftUI

/// Three-box level selector above a plan-style side-by-side comparison table (Free at every level).
struct LevelPickerView: View {
    @Binding var selected: RestrictionLevel
    var minLevel: RestrictionLevel = .light
    var maxLevel: RestrictionLevel = .strict

    private struct FeatureRow: Identifiable {
        let id = UUID()
        let label: LocalizedStringKey
        let light: Bool
        let standard: Bool
        let strict: Bool
    }

    #if os(macOS)
    private let rows: [FeatureRow] = [
        FeatureRow(label: "700,000+ gambling sites blocked", light: true, standard: true, strict: true),
        FeatureRow(label: "Optional crypto, trading & skins", light: true, standard: true, strict: true),
        FeatureRow(label: "7-day wait or trusted-person PIN", light: false, standard: true, strict: true),
        FeatureRow(label: "Trusted-person email alerts", light: false, standard: true, strict: true),
        FeatureRow(label: "Standard Mac account (can't uninstall)", light: false, standard: false, strict: true),
        FeatureRow(label: "Keep macOS admin rights", light: true, standard: true, strict: false),
    ]
    #else
    private let rows: [FeatureRow] = [
        FeatureRow(label: "700,000+ gambling sites blocked", light: true, standard: true, strict: true),
        FeatureRow(label: "Optional crypto, trading & skins", light: true, standard: true, strict: true),
        FeatureRow(label: "No device wipe needed", light: true, standard: true, strict: false),
        FeatureRow(label: "7-day wait or trusted-person PIN", light: false, standard: true, strict: true),
        FeatureRow(label: "Trusted-person email alerts", light: false, standard: true, strict: true),
        FeatureRow(label: "Supervised profile (blocks uninstall)", light: false, standard: false, strict: true),
    ]
    #endif

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 8) {
                ForEach(RestrictionLevel.allCases, id: \.self) { level in
                    let allowed = level >= minLevel && level <= maxLevel
                    let active = level == selected
                    Button {
                        if allowed { selected = level }
                    } label: {
                        VStack(spacing: 2) {
                            Text(level.localizedTitle)
                                .fontWeight(.bold)
                                .lineLimit(1)
                                .minimumScaleFactor(0.8)
                            Text(subtitle(for: level))
                                .font(.caption)
                                .multilineTextAlignment(.center)
                        }
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 10)
                        .padding(.horizontal, 4)
                        .background(active ? KTTheme.sky : KTTheme.morning)
                        .foregroundStyle(active ? KTTheme.morning : KTTheme.ink)
                        .overlay(
                            RoundedRectangle(cornerRadius: 12)
                                .stroke(active ? KTTheme.sky : KTTheme.sky.opacity(0.35), lineWidth: 2)
                        )
                        .clipShape(RoundedRectangle(cornerRadius: 12))
                        .opacity(allowed ? 1 : 0.45)
                    }
                    .buttonStyle(.plain)
                    .disabled(!allowed)
                }
            }

            Text(summary(for: selected))
                .font(.body)
                .foregroundStyle(KTTheme.ink)

            VStack(spacing: 0) {
                HStack(alignment: .top, spacing: 4) {
                    Text("Feature")
                        .font(.caption.bold())
                        .foregroundStyle(KTTheme.sky)
                        .frame(maxWidth: .infinity, alignment: .leading)
                    ForEach(RestrictionLevel.allCases, id: \.self) { level in
                        let allowed = level >= minLevel && level <= maxLevel
                        let active = level == selected
                        VStack(spacing: 2) {
                            Text(level.localizedTitle)
                                .font(.caption.bold())
                                .lineLimit(1)
                                .minimumScaleFactor(0.75)
                            Text(allowed ? String(localized: "Free") : String(localized: "Locked"))
                                .font(.caption2.bold())
                                .lineLimit(1)
                                .minimumScaleFactor(0.75)
                                .padding(.horizontal, 6)
                                .padding(.vertical, 2)
                                .background(active ? KTTheme.sky : KTTheme.sky.opacity(0.14))
                                .foregroundStyle(active ? KTTheme.morning : KTTheme.sky)
                                .clipShape(Capsule())
                        }
                        .frame(width: 76)
                        .padding(.vertical, 4)
                        .background(active ? KTTheme.sky.opacity(0.12) : .clear)
                        .clipShape(RoundedRectangle(cornerRadius: 8))
                        .onTapGesture { if allowed { selected = level } }
                    }
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 10)

                ForEach(rows) { row in
                    Divider()
                    HStack(spacing: 4) {
                        Text(row.label)
                            .font(.caption)
                            .foregroundStyle(KTTheme.ink)
                            .frame(maxWidth: .infinity, alignment: .leading)
                        cell(row.light, active: selected == .light)
                        cell(row.standard, active: selected == .standard)
                        cell(row.strict, active: selected == .strict)
                    }
                    .padding(.horizontal, 12)
                    .padding(.vertical, 8)
                }
            }
            .background(KTTheme.paper)
            .clipShape(RoundedRectangle(cornerRadius: 14))
            .overlay(RoundedRectangle(cornerRadius: 14).stroke(KTTheme.ink.opacity(0.14), lineWidth: 1))
        }
    }

    private func cell(_ included: Bool, active: Bool) -> some View {
        Text(included ? String(localized: "Yes") : "-")
            .font(included && active ? .caption.bold() : .caption)
            .foregroundStyle(included ? KTTheme.ink : KTTheme.ink.opacity(0.45))
            .frame(width: 76)
            .padding(.vertical, 3)
            .background(active ? KTTheme.sky.opacity(0.10) : .clear)
            .clipShape(RoundedRectangle(cornerRadius: 6))
    }

    private func subtitle(for level: RestrictionLevel) -> String {
        switch level {
        case .light: return String(localized: "Filter only")
        case .standard: return String(localized: "PIN or 7-day wait")
        case .strict: return String(localized: "Full device lock")
        }
    }

    private func summary(for level: RestrictionLevel) -> String {
        switch level {
        case .light:
            return String(localized: "Simple local DNS filter. Turn protection off or uninstall anytime.")
        case .standard:
            return String(localized: "Adds a 7-day wait or trusted-person PIN and optional email alerts with quick App Store setup.")
        case .strict:
            #if os(macOS)
            return String(localized: "Full Mac lock: system daemon plus standard user account so KeepTomorrow cannot be stopped on impulse.")
            #else
            return String(localized: "Full iPhone/iPad lock: supervised profile locking always-on DNS filtering and blocking app deletion.")
            #endif
        }
    }
}
