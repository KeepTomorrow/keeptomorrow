import KeepTomorrowCore
import SwiftUI

/// Three-box level selector above a plan-style side-by-side comparison table (Free at every level).
struct LevelPickerView: View {
    @Binding var selected: RestrictionLevel
    var minLevel: RestrictionLevel = .light
    var maxLevel: RestrictionLevel = .strict

    private struct FeatureRow: Identifiable {
        let id = UUID()
        let label: String
        let light: String
        let standard: String
        let strict: String
    }

    #if os(macOS)
    private let rows: [FeatureRow] = [
        FeatureRow(label: "700,000+ gambling sites blocked", light: "Yes", standard: "Yes", strict: "Yes"),
        FeatureRow(label: "Optional crypto, trading & skins", light: "Yes", standard: "Yes", strict: "Yes"),
        FeatureRow(label: "7-day wait or trusted-person PIN", light: "-", standard: "Yes", strict: "Yes"),
        FeatureRow(label: "Trusted-person email alerts", light: "-", standard: "Yes", strict: "Yes"),
        FeatureRow(label: "Standard Mac account (can't uninstall)", light: "-", standard: "-", strict: "Yes"),
        FeatureRow(label: "Keep macOS admin rights", light: "Yes", standard: "Yes", strict: "-"),
    ]
    #else
    private let rows: [FeatureRow] = [
        FeatureRow(label: "700,000+ gambling sites blocked", light: "Yes", standard: "Yes", strict: "Yes"),
        FeatureRow(label: "Optional crypto, trading & skins", light: "Yes", standard: "Yes", strict: "Yes"),
        FeatureRow(label: "Quick App Store install", light: "Yes", standard: "Yes", strict: "-"),
        FeatureRow(label: "7-day wait or trusted-person PIN", light: "-", standard: "Yes", strict: "Yes"),
        FeatureRow(label: "Trusted-person email alerts", light: "-", standard: "Yes", strict: "Yes"),
        FeatureRow(label: "Supervised profile (blocks uninstall)", light: "-", standard: "-", strict: "Yes"),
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
                            Text(level.title).fontWeight(.bold)
                            Text(subtitle(for: level)).font(.caption)
                        }
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 10)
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
                            Text(level.title).font(.caption.bold())
                            Text(allowed ? "Free" : "Locked")
                                .font(.caption2.bold())
                                .padding(.horizontal, 6)
                                .padding(.vertical, 2)
                                .background(active ? KTTheme.sky : KTTheme.sky.opacity(0.14))
                                .foregroundStyle(active ? KTTheme.morning : KTTheme.sky)
                                .clipShape(Capsule())
                        }
                        .frame(width: 64)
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

    private func cell(_ text: String, active: Bool) -> some View {
        Text(text)
            .font(text == "Yes" && active ? .caption.bold() : .caption)
            .foregroundStyle(text == "-" ? KTTheme.ink.opacity(0.45) : KTTheme.ink)
            .frame(width: 64)
            .padding(.vertical, 3)
            .background(active ? KTTheme.sky.opacity(0.10) : .clear)
            .clipShape(RoundedRectangle(cornerRadius: 6))
    }

    private func subtitle(for level: RestrictionLevel) -> String {
        switch level {
        case .light: return "Filter only"
        case .standard: return "PIN or 7-day wait"
        case .strict: return "Full device lock"
        }
    }

    private func summary(for level: RestrictionLevel) -> String {
        switch level {
        case .light:
            return "Simple local DNS filter. Turn protection off or uninstall anytime."
        case .standard:
            return "Adds a 7-day wait or trusted-person PIN and optional email alerts with quick App Store setup."
        case .strict:
            #if os(macOS)
            return "Full Mac lock: system daemon plus standard user account so KeepTomorrow cannot be stopped on impulse."
            #else
            return "Full iPhone/iPad lock: supervised profile locking always-on DNS filtering and blocking app deletion."
            #endif
        }
    }
}
