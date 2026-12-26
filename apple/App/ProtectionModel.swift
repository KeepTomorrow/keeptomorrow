import Foundation
import KeepTomorrowCore
import NetworkExtension
import SwiftUI

/// Shared app-group store, alerts sync, signed list updates and Network Extension controller for iPhone, iPad and Mac.
@MainActor
final class ProtectionModel: ObservableObject {
    static var appGroup: String {
        if let value = Bundle.main.object(forInfoDictionaryKey: "KTAppGroup") as? String,
           !value.isEmpty, !value.contains("$(") {
            return value
        }
        return "group.app.keeptomorrow"
    }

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
    @Published var availableCategories: [BlockCategory] = []
    @Published var updatingLists = false
    @Published var activating = false
    @Published var vpnActive = false
    @Published var vpnConnecting = false
    @Published var message: String?

    private var choice: AlertChoice
    private var server: AlertServerState
    private let defaults: UserDefaults
    private let api = KeepTomorrowApi()
    private var cachedProfileURL: URL?
    private var vpnObserver: NSObjectProtocol?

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
        availableCategories = loadAvailableCategories()

        vpnObserver = NotificationCenter.default.addObserver(
            forName: .NEVPNStatusDidChange,
            object: nil,
            queue: .main
        ) { [weak self] notification in
            guard let self, let connection = notification.object as? NEVPNConnection else { return }
            let status = connection.status
            Task { @MainActor in
                self.applyVpnStatus(status)
            }
        }

        Task { await onForeground() }
    }

    deinit {
        if let vpnObserver {
            NotificationCenter.default.removeObserver(vpnObserver)
        }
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
        guard !activating else { return }
        activating = true
        defer { activating = false }

        let hash = (level.requiresUnlock && mode == .trustedPerson && pin != nil) ? Pin.create(pin!) : nil
        state = LockState(
            locked: true,
            level: level,
            mode: level.requiresUnlock ? mode : .waitingPeriod,
            pinHash: hash,
            categories: categories.sorted(),
            lockedAt: Date()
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
        Task { await reloadFilterIfActive() }
        return true
    }

    func clearCategories() {
        state.categories = []
        Unlock.cancelRequest(state: &state)
        save()
        Task {
            await reloadFilterIfActive()
            await syncAlerts()
        }
    }

    enum CustomDomainAddResult {
        case added(String)
        case alreadyPresent(String)
        case invalid
        case limitReached
    }

    func addCustomDomain(_ input: String) -> CustomDomainAddResult {
        guard let domain = CustomDomains.parse(input) else { return .invalid }
        if state.customDomains.contains(domain) { return .alreadyPresent(domain) }
        if state.customDomains.count >= CustomDomains.maxCount { return .limitReached }
        state.customDomains = CustomDomains.normalizeAll(state.customDomains + [domain])
        save()
        Task { await reloadFilterIfActive() }
        return .added(domain)
    }

    func removeCustomDomain(_ domain: String, approved: Bool = false) -> Bool {
        let wanted = state.customDomains.filter { $0 != domain }
        if CustomDomains.needsUnlock(level: state.level, current: state.customDomains, wanted: wanted) && !approved {
            return false
        }
        state.customDomains = wanted
        save()
        Task { await reloadFilterIfActive() }
        return true
    }

    func clearCustomDomains() {
        state.customDomains = []
        Unlock.cancelRequest(state: &state)
        save()
        Task {
            await reloadFilterIfActive()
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
            let updated = try await ListUpdates.update(
                storageDirectory: storage,
                bundledVersion: bundledListVersion()
            )
            defaults.set(now, forKey: Self.lastListCheckKey)
            listVersion = installedListVersion()
            availableCategories = loadAvailableCategories()
            if updated {
                await reloadFilterIfActive()
            }
        } catch {
            // Keep existing verified or bundled lists on transient network errors.
        }
    }

    func supervisedProfileURL() -> URL? {
        if let cached = cachedProfileURL, FileManager.default.fileExists(atPath: cached.path) {
            return cached
        }
        let xml = SupervisedProfile.generate()
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("KeepTomorrow-Strict.mobileconfig")
        do {
            try xml.write(to: url, atomically: true, encoding: .utf8)
            cachedProfileURL = url
            return url
        } catch {
            return nil
        }
    }

    func refreshVpnStatus() async {
        do {
            let managers = try await NETunnelProviderManager.loadAllFromPreferences()
            applyVpnStatus(managers.first?.connection.status ?? .disconnected)
        } catch {
            applyVpnStatus(.disconnected)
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
            if manager.connection.status != .connected && manager.connection.status != .connecting {
                try manager.connection.startVPNTunnel()
            }
            applyVpnStatus(manager.connection.status)
            message = nil
        } catch {
            applyVpnStatus(.disconnected)
            message = String(localized: "Allow the local VPN configuration in Settings to start blocking.")
        }
    }

    /// Asks the running tunnel extension to hot-reload its memory-mapped blocklists with zero downtime.
    private func reloadFilterIfActive() async {
        do {
            let managers = try await NETunnelProviderManager.loadAllFromPreferences()
            guard let manager = managers.first, manager.connection.status == .connected else { return }
            if let session = manager.connection as? NETunnelProviderSession {
                let reloaded: Bool = await withCheckedContinuation { continuation in
                    do {
                        try session.sendProviderMessage(Data("reload".utf8)) { reply in
                            continuation.resume(returning: reply != nil)
                        }
                    } catch {
                        continuation.resume(returning: false)
                    }
                }
                if reloaded { return }
            }
            manager.connection.stopVPNTunnel()
            try? await Task.sleep(nanoseconds: 400_000_000)
            try manager.connection.startVPNTunnel()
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
            applyVpnStatus(.disconnected)
        } catch {
            applyVpnStatus(.disconnected)
        }
    }

    private func applyVpnStatus(_ status: NEVPNStatus) {
        vpnActive = (status == .connected)
        vpnConnecting = (status == .connecting || status == .reasserting)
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

    private func bundledListRoot() -> URL? {
        let fm = FileManager.default
        if let plugIns = Bundle.main.builtInPlugInsURL {
            let appex = plugIns.appendingPathComponent("DnsFilter.appex", isDirectory: true)
            let candidates = [
                appex.appendingPathComponent("BundledLists", isDirectory: true),
                appex.appendingPathComponent("Contents/Resources/BundledLists", isDirectory: true),
            ]
            for url in candidates where fm.fileExists(atPath: url.path) {
                return url
            }
        }
        return nil
    }

    private func bundledListVersion() -> Int64 {
        bundledListRoot()
            .flatMap { try? String(contentsOf: $0.appendingPathComponent("lists.version"), encoding: .utf8) }
            .flatMap { Int64($0.trimmingCharacters(in: .whitespacesAndNewlines)) } ?? 0
    }

    private func installedListVersion() -> Int64? {
        let listsDir = sharedStorageDirectory().appendingPathComponent("lists", isDirectory: true)
        if let downloaded = ListUpdates.installed(in: listsDir)?.version {
            return max(downloaded, bundledListVersion())
        }
        let bundled = bundledListVersion()
        return bundled > 0 ? bundled : nil
    }

    private func loadAvailableCategories() -> [BlockCategory] {
        let listsDir = sharedStorageDirectory().appendingPathComponent("lists", isDirectory: true)
        if ListUpdates.installed(in: listsDir) != nil {
            let downloaded = Blocklist.availableCategories(in: listsDir)
            if !downloaded.isEmpty { return downloaded }
        }
        if let bundled = bundledListRoot() {
            return Blocklist.availableCategories(in: bundled)
        }
        return []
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
