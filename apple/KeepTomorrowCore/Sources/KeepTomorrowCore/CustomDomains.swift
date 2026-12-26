import Foundation

/// Normalizes and validates user-added custom blocked domains (stored locally, never sent anywhere).
/// Rejects KeepTomorrow's own domain so updates and alerts can't be broken by mistake.
public enum CustomDomains {
    public static let maxCount = 500
    private static let ownDomain = "keeptomorrow.app"

    public static func parse(_ input: String) -> String? {
        guard let domain = Reports.domain(from: input), !isProtected(domain) else { return nil }
        return domain
    }

    public static func isProtected(_ domain: String) -> Bool {
        domain == ownDomain || domain.hasSuffix(".\(ownDomain)")
    }

    public static func normalizeAll(_ inputs: [String]) -> [String] {
        Array(Set(inputs.compactMap(parse))).sorted()
    }

    /// Adding custom domains is instant; removing one needs an unlock at Standard or Strict.
    public static func needsUnlock(level: RestrictionLevel, current: [String], wanted: [String]) -> Bool {
        level.requiresUnlock && !Set(current).subtracting(Set(wanted)).isEmpty
    }
}
