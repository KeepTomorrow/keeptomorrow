import Foundation
import KeepTomorrowCore
import NetworkExtension
import SwiftUI

/// Shared app-group store, alerts sync, signed list updates and Network Extension controller for iPhone, iPad and Mac.
@MainActor
final class ProtectionModel: ObservableObject {
    static let appGroup = "group.app.keeptomorrow"
    private static let stateKey = "lock_state"
    private static let welcomeKey = "welcome_done"
    private static let contactKey = "trusted_contact"
    private static let choiceKey = "alert_choice"
    private static let serverKey = "alert_server"
    private static let lastListCheckKey = "lists_last_check"
    private static let listCheckInterval: TimeInterval = 12 * 3600

    #if os(macOS)
    private static let platform: KeepTomorrowApi.Platform = .macos
    #else
    private static let platform: KeepTomorrowApi.Platform = .ios
    #endif

    @Published var welcomed: Bool
    @Published var state: LockState
    @Published var contact: Contact?
    @Published var trustedStatus: (Contact, TrustedStatus)?
    @Published var listVersion: Int64?
    @Published var updatingLists = false
    @Published var vpnActive = false
    @Published var message: String?

    private var choice: AlertChoice
    private var server: AlertServerState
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
        let initialContact: Contact?
        if let raw = store.data(forKey: Self.contactKey),
           let decoded = try? JSONDecoder().decode(Contact.self, from: raw) {
            initialContact = decoded
        } else {
            initialContact = nil
        }
        contact = initialContact
        if let raw = store.data(forKey: Self.choiceKey),
           let decoded = try? JSONDecoder().decode(AlertChoice.self, from: raw) {
            choice = decoded
        } else {
            choice = AlertChoice(contact: initialContact, confirmsWanted: initialContact != nil ? 1 : 0)
        }
        if let raw = store.data(forKey: Self.serverKey),
           let decoded = try? JSONDecoder().decode(AlertServerState.self, from: raw) {
            server = decoded
        } else {
            server = AlertServerState()
        }
        trustedStatus = AlertsSync.status(choice: choice, server: server)
        listVersion = installedListVersion()
        Task { await onForeground() }
    }

    func onForeground() async {
        await refreshVpnStatus()
        await syncAlerts()
        await refreshLists(force: false)
    }

    func completeWelcome() {
        welcomed = true
        defaults.set(true, forKey: Self.welcomeKey)
    }

    func activate(level: RestrictionLevel, mode: UnlockMode, pin: String?, contact: Contact?, categories: [BlockCategory]) async {
        let hash = (level.requiresUnlock && mode == .trustedPerson && pin != nil) ? Pin.create(pin!) : nil
        state = LockState(
            locked: true,
            level: level,
            mode: level.requiresUnlock ? mode : .waitingPeriod,
            pinHash: hash,
            categories: categories.sorted()
        )
        let activeContact = (level.requiresUnlock && mode == .trustedPerson) ? contact : nil
        self.contact = activeContact
        updateAlertContact(activeContact)
        save()
        await startVpn()
        await syncAlerts()
    }

    /// Upgrading to a stricter level needs no unlock and keeps existing categories and unlock settings.
    func upgrade(to target: RestrictionLevel, mode: UnlockMode? = nil, pin: String? = nil, contact: Contact? = nil) async {
        guard Unlock.isUpgrade(from: state.level, to: target) else { return }
        if !state.level.requiresUnlock {
            let chosenMode = mode ?? .waitingPeriod
            let hash = (chosenMode == .trustedPerson && pin != nil) ? Pin.create(pin!) : nil
            state.mode = chosenMode
            state.pinHash = hash
            let activeContact = chosenMode == .trustedPerson ? contact : nil
            self.contact = activeContact
            updateAlertContact(activeContact)
        }
        state.level = target
        save()
        await startVpn()
        await syncAlerts()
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
            updateAlertContact(nil)
        }
        save()
        await startVpn()
        await syncAlerts()
    }

    func setCategory(_ category: BlockCategory, on: Bool, approved: Bool = false) -> Bool {
        let current = Set(state.categories)
        var wanted = current
        if on { wanted.insert(category) } else { wanted.remove(category) }
        if Unlock.needsUnlockForCategories(level: state.level, current: current, wanted: wanted) && !approved {
            return false
        }
        state.categories = wanted.sorted()
        save()
        Task { await restartVpnIfActive() }
        return true
    }

    func clearCategories() {
        state.categories = []
        Unlock.cancelRequest(state: &state)
        save()
        Task {
            await restartVpnIfActive()
            await syncAlerts()
        }
    }

    func tryPin(_ pin: String) -> Unlock.PinResult {
        let result = Unlock.tryPin(state: &state, pin: pin, now: Date())
        save()
        return result
    }

    func requestUnlock() {
        Unlock.request(state: &state, now: Date())
        save()
        Task { await syncAlerts() }
    }

    func cancelUnlock() {
        Unlock.cancelRequest(state: &state)
        save()
        Task { await syncAlerts() }
    }

    func resendConfirmEmail() {
        guard choice.contact != nil else { return }
        choice.confirmsWanted += 1
        save()
        Task { await syncAlerts() }
    }

    func removeLock() async {
        state = LockState()
        contact = nil
        choice.contact = nil
        choice.removals += 1
        welcomed = false
        defaults.set(false, forKey: Self.welcomeKey)
        save()
        await stopVpn()
        await syncAlerts()
    }

    func reportSite(_ domain: String) async -> Bool {
        await api.reportSite(domain: domain)
    }

    func refreshLists(force: Bool = true) async {
        guard !updatingLists else { return }
        let now = Date().timeIntervalSince1970
        let last = defaults.double(forKey: Self.lastListCheckKey)
        if !force && last > 0 && (now - last) < Self.listCheckInterval {
            return
        }
        updatingLists = true
        defer { updatingLists = false }
        let storage = sharedStorageDirectory()
        do {
            let updated = try await ListUpdates.update(storageDirectory: storage)
            defaults.set(now, forKey: Self.lastListCheckKey)
            listVersion = installedListVersion()
            if updated {
                await restartVpnIfActive()
            }
        } catch {
            // Keep existing verified or bundled lists on transient network errors.
        }
    }

    func supervisedProfileURL() -> URL? {
        let xml = SupervisedProfile.generate()
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("KeepTomorrow-Strict.mobileconfig")
        do {
            try xml.write(to: url, atomically: true, encoding: .utf8)
            return url
        } catch {
            return nil
        }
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

    private func restartVpnIfActive() async {
        do {
            let managers = try await NETunnelProviderManager.loadAllFromPreferences()
            if let manager = managers.first, manager.connection.status == .connected {
                manager.connection.stopVPNTunnel()
                try? await Task.sleep(nanoseconds: 400_000_000)
                try manager.connection.startVPNTunnel()
                vpnActive = true
            }
        } catch {
            // Next connection picks up the updated state automatically.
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

    private func updateAlertContact(_ next: Contact?) {
        if AlertsSync.mustSend(choice: choice, server: server, next: next) && next != nil {
            choice.confirmsWanted += 1
        }
        choice.contact = next
    }

    private func syncAlerts() async {
        var nextServer = server
        let snapshotChoice = choice
        let snapshotState = state
        do {
            try await AlertsSync.sync(
                choice: snapshotChoice,
                server: &nextServer,
                lock: snapshotState,
                platform: Self.platform,
                transport: api,
                now: Date()
            )
        } catch {
            // State saved below so refused/notSent statuses persist cleanly.
        }
        server = nextServer
        save()
    }

    private func sharedStorageDirectory() -> URL {
        if let group = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: Self.appGroup) {
            return group
        }
        return FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? FileManager.default.temporaryDirectory
    }

    private func installedListVersion() -> Int64? {
        let listsDir = sharedStorageDirectory().appendingPathComponent("lists", isDirectory: true)
        return ListUpdates.installed(in: listsDir)?.version
    }

    private func save() {
        if let data = try? JSONEncoder().encode(state) { defaults.set(data, forKey: Self.stateKey) }
        if let contact, let data = try? JSONEncoder().encode(contact) {
            defaults.set(data, forKey: Self.contactKey)
        } else {
            defaults.removeObject(forKey: Self.contactKey)
        }
        if let data = try? JSONEncoder().encode(choice) { defaults.set(data, forKey: Self.choiceKey) }
        if let data = try? JSONEncoder().encode(server) { defaults.set(data, forKey: Self.serverKey) }
        trustedStatus = AlertsSync.status(choice: choice, server: server)
    }
}
