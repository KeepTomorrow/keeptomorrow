import Foundation

/// How strict protection is, from a filter you can switch off to a full system lock.
public enum RestrictionLevel: String, Codable, CaseIterable, Comparable, Sendable {
    case light
    case standard
    case strict

    private var rank: Int {
        switch self {
        case .light: return 0
        case .standard: return 1
        case .strict: return 2
        }
    }

    public static func < (lhs: RestrictionLevel, rhs: RestrictionLevel) -> Bool {
        lhs.rank < rhs.rank
    }

    /// True when loosening or removing protection requires a PIN or waiting period.
    public var requiresUnlock: Bool { rank >= RestrictionLevel.standard.rank }

    /// True when OS-level enforcement (macOS standard account or supervised iOS profile) is expected.
    public var requiresSystemLock: Bool { self == .strict }

    public var title: String {
        switch self {
        case .light: return "Light"
        case .standard: return "Standard"
        case .strict: return "Strict"
        }
    }
}
