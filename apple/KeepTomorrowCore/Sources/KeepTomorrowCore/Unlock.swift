import Foundation

/// Rules for lifting, upgrading and downgrading protection. Matches Android and Windows.
public enum Unlock {
    public static let openDays = 2
    private static let daySeconds: TimeInterval = 24 * 60 * 60

    public enum PinResult: Equatable, Sendable {
        case ok
        case wrong
        case tryLater(TimeInterval)
    }

    public static func waitingDays(for mode: UnlockMode) -> Int {
        switch mode {
        case .trustedPerson: return 30
        case .waitingPeriod: return 7
        }
    }

    public static func tryPin(state: inout LockState, pin: String, now: Date) -> PinResult {
        if let waitUntil = state.waitUntil, waitUntil > now {
            return .tryLater(waitUntil.timeIntervalSince(now))
        }
        guard let stored = state.pinHash else { return .wrong }
        if Pin.matches(pin, stored) {
            state.failures = 0
            state.waitUntil = nil
            return .ok
        }
        state.failures += 1
        let wait = Pin.waitAfter(failures: state.failures)
        state.waitUntil = wait > 0 ? now.addingTimeInterval(wait) : nil
        return .wrong
    }

    /// Starts the waiting period. Calling again does not restart an active wait.
    public static func request(state: inout LockState, now: Date) {
        if state.unlockRequestedAt == nil { state.unlockRequestedAt = now }
    }

    public static func cancelRequest(state: inout LockState) {
        state.unlockRequestedAt = nil
    }

    public static func readyAt(_ state: LockState) -> Date? {
        state.unlockRequestedAt?.addingTimeInterval(Double(waitingDays(for: state.mode)) * daySeconds)
    }

    public static func isReady(_ state: LockState, now: Date) -> Bool {
        guard let at = readyAt(state) else { return false }
        return now >= at && now < at.addingTimeInterval(Double(openDays) * daySeconds)
    }

    public static func hasLapsed(_ state: LockState, now: Date) -> Bool {
        guard let at = readyAt(state) else { return false }
        return now >= at.addingTimeInterval(Double(openDays) * daySeconds)
    }

    /// Switching a category on is instant; switching one off needs an unlock at Standard or Strict.
    public static func needsUnlockForCategories(level: RestrictionLevel, current: Set<BlockCategory>, wanted: Set<BlockCategory>) -> Bool {
        level.requiresUnlock && !current.subtracting(wanted).isEmpty
    }

    /// Moving up to a stricter level is always allowed; moving down requires an unlock.
    public static func isUpgrade(from current: RestrictionLevel, to wanted: RestrictionLevel) -> Bool {
        wanted > current
    }

    public static func isDowngrade(from current: RestrictionLevel, to wanted: RestrictionLevel) -> Bool {
        wanted < current
    }

    public static func needsUnlockForLevel(from current: RestrictionLevel, to wanted: RestrictionLevel) -> Bool {
        current.requiresUnlock && isDowngrade(from: current, to: wanted)
    }
}
