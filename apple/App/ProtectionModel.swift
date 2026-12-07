import Foundation
import KeepTomorrowCore
import NetworkExtension
import SwiftUI

/// Shared app-group store and Network Extension controller for iPhone, iPad and Mac.
@MainActor
final class ProtectionModel: ObservableObject {
    static let appGroup = "group.app.keeptomorrow"
    private static let stateKey = "lock_state"
    private static let welcomeKey = "welcome_done"
    private static let contactKey = "trusted_contact"

    @Published var welcomed: Bool
    @Published var state: LockState
    @Published var contact: Contact?
    @Published var vpnActive = false
    @Published var message: String?

    private let defaults: UserDefaults
    private let api = KeepTomorrowApi()

    init() {
        let store = UserDefaults(suiteName: Self.appGroup) ?? .standard
        defaults = store
        welcomed = store.bool(forKey: Self.welcomeKey)
        if let raw = store.data(forKey: Self.stateKey),
           let decoded = try? JSONDecoder().decode(LockState.self, from: raw) {
            state = decoded
        } else {
            state = LockState()
        }
        if let raw = store.data(forKey: Self.contactKey),
           let decoded = try? JSONDecoder().decode(Contact.self, from: raw) {
            contact = decoded
        }
        Task { await refreshVpnStatus() }
    }

    func completeWelcome() {
        welcomed = true
        defaults.set(true, forKey: Self.welcomeKey)
    }

    func activate(level: RestrictionLevel, mode: UnlockMode, pin: String?, contact: Contact?, categories: [Category]) async {
        let hash = (level.requiresUnlock && mode == .trustedPerson && pin != nil) ? Pin.create(pin!) : nil
        state = LockState(
            locked: true,
            level: level,
            mode: level.requiresUnlock ? mode : .waitingPeriod,
            pinHash: hash,
            categories: categories.sorted()
        )
        self.contact = (level.requiresUnlock && mode == .trustedPerson) ? contact : nil
        save()
        await startVpn()
    }

    /// Upgrading to a stricter level needs no unlock and keeps existing categories and unlock settings.
    func upgrade(to target: RestrictionLevel, mode: UnlockMode? = nil, pin: String? = nil, contact: Contact? = nil) async {
        guard Unlock.isUpgrade(from: state.level, to: target) else { return }
        if !state.level.requiresUnlock {
            let chosenMode = mode ?? .waitingPeriod
            let hash = (chosenMode == .trustedPerson && pin != nil) ? Pin.create(pin!) : nil
            state.mode = chosenMode
            state.pinHash = hash
            self.contact = chosenMode == .trustedPerson ? contact : nil
        }
        state.level = target
        save()
        await startVpn()
    }

    /// Downgrading requires an approved unlock first.
    func downgrade(to target: RestrictionLevel) async {
        guard Unlock.isDowngrade(from: state.level, to: target) else { return }
        state.level = target
        Unlock.cancelRequest(state: &state)
        if !target.requiresUnlock {
            state.pinHash = nil
            state.mode = .waitingPeriod
            contact = nil
        }
        save()
        await startVpn()
    }

    func setCategory(_ category: Category, on: Bool, approved: Bool = false) -> Bool {
        var current = Set(state.categories)
        var wanted = current
        if on { wanted.insert(category) } else { wanted.remove(category) }
        if Unlock.needsUnlockForCategories(level: state.level, current: current, wanted: wanted) && !approved {
            return false
        }
        state.categories = wanted.sorted()
        save()
        Task { await startVpn() }
        return true
    }

    func clearCategories() {
        state.categories = []
        Unlock.cancelRequest(state: &state)
        save()
        Task { await startVpn() }
    }

    func tryPin(_ pin: String) -> Unlock.PinResult {
        let result = Unlock.tryPin(state: &state, pin: pin, now: Date())
        save()
        return result
    }

    func requestUnlock() {
        Unlock.request(state: &state, now: Date())
        save()
    }

    func cancelUnlock() {
        Unlock.cancelRequest(state: &state)
        save()
    }

    func removeLock() async {
        state = LockState()
        contact = nil
        welcomed = false
        defaults.set(false, forKey: Self.welcomeKey)
        save()
        await stopVpn()
    }

    func reportSite(_ domain: String) async -> Bool {
        await api.reportSite(domain: domain)
    }

    func refreshVpnStatus() async {
        do {
            let managers = try await NETunnelProviderManager.loadAllFromPreferences()
            vpnActive = managers.first?.connection.status == .connected
        } catch {
            vpnActive = false
        }
    }

    func startVpn() async {
        do {
            let managers = try await NETunnelProviderManager.loadAllFromPreferences()
            let manager = managers.first ?? NETunnelProviderManager()
            let proto = NETunnelProviderProtocol()
            proto.providerBundleIdentifier = "app.keeptomorrow.dnsfilter"
            proto.serverAddress = "KeepTomorrow Local DNS"
            manager.protocolConfiguration = proto
            manager.localizedDescription = "KeepTomorrow"
            manager.isEnabled = true
            manager.isOnDemandEnabled = true
            let rule = NEOnDemandRuleConnect()
            rule.interfaceTypeMatch = .any
            manager.onDemandRules = [rule]
            try await manager.saveToPreferences()
            try await manager.loadFromPreferences()
            try manager.connection.startVPNTunnel()
            vpnActive = true
            message = nil
        } catch {
            message = "Allow the local VPN configuration in Settings to start blocking."
        }
    }

    private func stopVpn() async {
        do {
            let managers = try await NETunnelProviderManager.loadAllFromPreferences()
            for manager in managers {
                manager.isOnDemandEnabled = false
                try? await manager.saveToPreferences()
                manager.connection.stopVPNTunnel()
            }
            vpnActive = false
        } catch {
            vpnActive = false
        }
    }

    private func save() {
        if let data = try? JSONEncoder().encode(state) { defaults.set(data, forKey: Self.stateKey) }
        if let contact, let data = try? JSONEncoder().encode(contact) {
            defaults.set(data, forKey: Self.contactKey)
        } else {
            defaults.removeObject(forKey: Self.contactKey)
        }
    }
}
