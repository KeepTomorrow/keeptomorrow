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

    public init(
        locked: Bool = false,
        level: RestrictionLevel = .strict,
        mode: UnlockMode = .trustedPerson,
        pinHash: Pin.Hash? = nil,
        failures: Int = 0,
        waitUntil: Date? = nil,
        unlockRequestedAt: Date? = nil,
        categories: [BlockCategory] = []
    ) {
        self.locked = locked
        self.level = level
        self.mode = mode
        self.pinHash = pinHash
        self.failures = failures
        self.waitUntil = waitUntil
        self.unlockRequestedAt = unlockRequestedAt
        self.categories = categories
    }
}
