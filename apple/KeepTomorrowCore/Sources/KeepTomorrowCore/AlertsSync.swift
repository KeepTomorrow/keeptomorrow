import Foundation

/// Where the trusted person stands, matching Android and Windows.
public enum TrustedStatus: String, Codable, Equatable, Sendable {
    case sending
    case waiting
    case confirmed
    case stopped
    case limited
    case notSent
}

/// Persisted user intent for trusted-person emails (written by UI, read by sync).
public struct AlertChoice: Codable, Equatable, Sendable {
    public var contact: Contact?
    public var confirmsWanted: Int = 0
    public var removals: Int = 0

    public init(contact: Contact? = nil, confirmsWanted: Int = 0, removals: Int = 0) {
        self.contact = contact
        self.confirmsWanted = confirmsWanted
        self.removals = removals
    }
}

/// Persisted server sync state (written only by sync so neither overwrites the other).
public struct AlertServerState: Codable, Equatable, Sendable {
    public var device: KeepTomorrowApi.DeviceCredentials?
    public var confirmsSent: Int = 0
    public var refused: Int = 0
    public var trusted: TrustedStatus = .waiting
    public var unlockSentFor: Date?
    public var removalsSent: Int = 0

    public init(
        device: KeepTomorrowApi.DeviceCredentials? = nil,
        confirmsSent: Int = 0,
        refused: Int = 0,
        trusted: TrustedStatus = .waiting,
        unlockSentFor: Date? = nil,
        removalsSent: Int = 0
    ) {
        self.device = device
        self.confirmsSent = confirmsSent
        self.refused = refused
        self.trusted = trusted
        self.unlockSentFor = unlockSentFor
        self.removalsSent = removalsSent
    }
}

public protocol AlertsTransport: Sendable {
    func register(platform: KeepTomorrowApi.Platform, mode: UnlockMode) async throws -> KeepTomorrowApi.DeviceCredentials
    func setTrusted(device: KeepTomorrowApi.DeviceCredentials, contact: Contact) async throws
    func checkIn(device: KeepTomorrowApi.DeviceCredentials) async throws
    func confirmedStatus(device: KeepTomorrowApi.DeviceCredentials) async throws -> Bool?
    func unlockRequested(device: KeepTomorrowApi.DeviceCredentials, days: Int) async throws
    func unlockCancelled(device: KeepTomorrowApi.DeviceCredentials) async throws
    func leave(device: KeepTomorrowApi.DeviceCredentials) async throws
    func remove(device: KeepTomorrowApi.DeviceCredentials) async throws
}

/// Synchronizes trusted-person alerts and daily check-ins with KeepTomorrow's server.
public enum AlertsSync {
    public static func status(choice: AlertChoice, server: AlertServerState) -> (Contact, TrustedStatus)? {
        guard let contact = choice.contact else { return nil }
        let state: TrustedStatus = (choice.confirmsWanted == server.confirmsSent || choice.confirmsWanted == server.refused)
            ? server.trusted : .sending
        return (contact, state)
    }

    public static func mustSend(choice: AlertChoice, server: AlertServerState, next: Contact?) -> Bool {
        next?.email != choice.contact?.email
            || next?.name != choice.contact?.name
            || (next != nil && status(choice: choice, server: server)?.1 == .stopped)
    }

    public static func sync(
        choice: AlertChoice,
        server: inout AlertServerState,
        lock: LockState,
        platform: KeepTomorrowApi.Platform,
        transport: AlertsTransport,
        now: Date
    ) async throws {
        if server.removalsSent != choice.removals {
            if let removed = server.device { try await ignoreUnauthorized { try await transport.remove(device: removed) } }
            server.device = nil
            server.removalsSent = choice.removals
        }
        guard lock.locked, lock.level.requiresUnlock, lock.mode == .trustedPerson, let contact = choice.contact else {
            if let device = server.device {
                if lock.locked { try await ignoreUnauthorized { try await transport.leave(device: device) } }
                try await ignoreUnauthorized { try await transport.remove(device: device) }
                server.device = nil
            }
            return
        }

        do {
            try await update(choice: choice, contact: contact, server: &server, lock: lock, platform: platform, transport: transport, now: now)
        } catch let err as NSError where err.code == 401 {
            server.device = nil
            try await update(choice: choice, contact: contact, server: &server, lock: lock, platform: platform, transport: transport, now: now)
        }
    }

    private static func update(
        choice: AlertChoice,
        contact: Contact,
        server: inout AlertServerState,
        lock: LockState,
        platform: KeepTomorrowApi.Platform,
        transport: AlertsTransport,
        now: Date
    ) async throws {
        let device: KeepTomorrowApi.DeviceCredentials
        if let existing = server.device {
            device = existing
        } else {
            device = try await transport.register(platform: platform, mode: lock.mode)
            server.device = device
            server.confirmsSent = 0
            server.refused = 0
            server.unlockSentFor = nil
        }

        if server.confirmsSent != choice.confirmsWanted {
            do {
                try await transport.setTrusted(device: device, contact: contact)
                server.confirmsSent = choice.confirmsWanted
                server.trusted = .waiting
            } catch let err as NSError where err.code == 429 || err.code == 502 {
                server.trusted = err.code == 429 ? .limited : .notSent
                server.refused = choice.confirmsWanted
            }
        }

        let requested = Unlock.hasLapsed(lock, now: now) ? nil : lock.unlockRequestedAt
        if server.unlockSentFor != nil && server.unlockSentFor != requested {
            try await transport.unlockCancelled(device: device)
            server.unlockSentFor = nil
        }
        if let req = requested, server.unlockSentFor == nil {
            let elapsedDays = Int(now.timeIntervalSince(req) / 86_400)
            let days = max(0, min(60, Unlock.waitingDays(for: lock.mode) - elapsedDays))
            try await transport.unlockRequested(device: device, days: days)
            server.unlockSentFor = req
        }

        try await transport.checkIn(device: device)
        if server.confirmsSent == choice.confirmsWanted {
            switch try await transport.confirmedStatus(device: device) {
            case true?: server.trusted = .confirmed
            case false?: server.trusted = .waiting
            case nil: server.trusted = .stopped
            }
        }
        if server.trusted == .notSent {
            throw NSError(domain: "AlertsSync", code: 502, userInfo: [NSLocalizedDescriptionKey: "Email not sent"])
        }
    }

    private static func ignoreUnauthorized(_ work: () async throws -> Void) async throws {
        do {
            try await work()
        } catch let err as NSError where err.code == 401 {
            // Already deleted on the server.
        }
    }
}
