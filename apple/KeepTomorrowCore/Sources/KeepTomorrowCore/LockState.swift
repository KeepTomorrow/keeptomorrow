import Foundation

/// How a Standard or Strict lock can be lifted.
public enum UnlockMode: String, Codable, Sendable {
    case trustedPerson
    case waitingPeriod
}

/// Everything the lock remembers while protection is on.
public struct LockState: Codable, Equatable, Sendable {
    public var locked: Bool
    public var level: RestrictionLevel
    public var mode: UnlockMode
    public var pinHash: Pin.Hash?
    public var failures: Int
    public var waitUntil: Date?
    public var unlockRequestedAt: Date?
    public var categories: [BlockCategory]
    public var lockedAt: Date?
    public var customDomains: [String]

    public init(
        locked: Bool = false,
        level: RestrictionLevel = .strict,
        mode: UnlockMode = .trustedPerson,
        pinHash: Pin.Hash? = nil,
        failures: Int = 0,
        waitUntil: Date? = nil,
        unlockRequestedAt: Date? = nil,
        categories: [BlockCategory] = [],
        lockedAt: Date? = nil,
        customDomains: [String] = []
    ) {
        self.locked = locked
        self.level = level
        self.mode = mode
        self.pinHash = pinHash
        self.failures = failures
        self.waitUntil = waitUntil
        self.unlockRequestedAt = unlockRequestedAt
        self.categories = categories
        self.lockedAt = lockedAt
        self.customDomains = customDomains
    }

    enum CodingKeys: String, CodingKey {
        case locked, level, mode, pinHash, failures, waitUntil, unlockRequestedAt, categories, lockedAt, customDomains
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        locked = try c.decodeIfPresent(Bool.self, forKey: .locked) ?? false
        level = try c.decodeIfPresent(RestrictionLevel.self, forKey: .level) ?? .strict
        mode = try c.decodeIfPresent(UnlockMode.self, forKey: .mode) ?? .trustedPerson
        pinHash = try c.decodeIfPresent(Pin.Hash.self, forKey: .pinHash)
        failures = try c.decodeIfPresent(Int.self, forKey: .failures) ?? 0
        waitUntil = try c.decodeIfPresent(Date.self, forKey: .waitUntil)
        unlockRequestedAt = try c.decodeIfPresent(Date.self, forKey: .unlockRequestedAt)
        categories = try c.decodeIfPresent([BlockCategory].self, forKey: .categories) ?? []
        lockedAt = try c.decodeIfPresent(Date.self, forKey: .lockedAt)
        customDomains = try c.decodeIfPresent([String].self, forKey: .customDomains) ?? []
    }

    /// Whole days elapsed since `lockedAt`, or 0 when unset or before `lockedAt`. Local only.
    public func protectedDays(now: Date = Date()) -> Int {
        guard let lockedAt else { return 0 }
        return max(0, Int(floor(now.timeIntervalSince(lockedAt) / 86_400)))
    }
}
