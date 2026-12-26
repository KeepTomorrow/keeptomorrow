import KeepTomorrowCore
import SwiftUI

struct HomeView: View {
    @EnvironmentObject var model: ProtectionModel
    @State private var showUnlock = false
    @State private var showUpgrade = false
    @State private var showReport = false
    @State private var showCustomSites = false
    @State private var showHelp = false
    @State private var errorNote: String?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                Text(statusHeading)
                    .font(.largeTitle.bold())
                    .foregroundStyle(KTTheme.ink)
                Text(String(localized: "Gambling sites are blocked on this device. Restriction level: \(model.state.level.localizedTitle)."))
                if let lockedAt = model.state.lockedAt {
                    let startDate = lockedAt.formatted(date: .abbreviated, time: .omitted)
                    let protectedDays = model.state.protectedDays()
                    if protectedDays <= 0 {
                        Text(String(localized: "Protected since today (\(startDate))."))
                            .foregroundStyle(KTTheme.sky)
                    } else {
                        let daysText = String(localized: "\(protectedDays) days")
                        Text(String(localized: "Protected for \(daysText) (since \(startDate))."))
                            .foregroundStyle(KTTheme.sky)
                    }
                }

                if let msg = model.message ?? errorNote {
                    Text(msg).foregroundStyle(KTTheme.error)
                }

                if !model.vpnActive && !model.vpnConnecting {
                    Button("Start local DNS filter") {
                        Task { await model.startVpn() }
                    }
                    .buttonStyle(.borderedProminent)
                }

                if let (contact, status) = model.trustedStatus {
                    trustedStatusCard(contact: contact, status: status)
                }

                if model.state.level == .strict {
                    strictEnforcementCard
                }

                if !model.availableCategories.isEmpty {
                    Text("Also block").font(.headline).padding(.top, 6)
                    ForEach(model.availableCategories, id: \.self) { category in
                        let isOn = model.state.categories.contains(category)
                        Toggle(isOn: Binding(
                            get: { isOn },
                            set: { wantOn in
                                if !model.setCategory(category, on: wantOn) {
                                    errorNote = String(localized: "Switching off a category needs an unlock first.")
                                } else {
                                    errorNote = nil
                                }
                            }
                        )) {
                            VStack(alignment: .leading) {
                                Text(category.localizedTitle).fontWeight(.semibold)
                                Text(category.localizedDescription).font(.caption).foregroundStyle(KTTheme.sky)
                            }
                        }
                    }
                }

                HStack {
                    Text(model.listVersion.map { String(localized: "Blocklist v\(String($0)) (verified)") } ?? String(localized: "Bundled blocklists"))
                        .font(.caption)
                        .foregroundStyle(KTTheme.sky)
                    Spacer()
                    Button(model.updatingLists ? String(localized: "Checking...") : String(localized: "Check for list updates")) {
                        Task { await model.refreshLists(force: true) }
                    }
                    .font(.caption)
                    .disabled(model.updatingLists)
                }
                .padding(.top, 4)

                VStack(alignment: .leading, spacing: 10) {
                    if model.state.level < .strict {
                        Button(model.state.level == .light ? String(localized: "Upgrade restriction level") : String(localized: "Upgrade to Strict")) {
                            showUpgrade = true
                        }
                        .buttonStyle(.borderedProminent)
                    }
                    if model.state.level.requiresUnlock {
                        Button("Unlock options") { showUnlock = true }.buttonStyle(.bordered)
                    } else {
                        Button("Turn off protection") {
                            Task { await model.removeLock() }
                        }
                        .buttonStyle(.bordered)
                    }
                    let customCount = model.state.customDomains.count
                    Button(
                        customCount > 0
                            ? String(localized: "Custom blocked sites (\(String(customCount)))")
                            : String(localized: "Custom blocked sites")
                    ) { showCustomSites = true }
                    .buttonStyle(.bordered)
                    Button("Free help and support") { showHelp = true }.buttonStyle(.bordered)
                    Button("Report a wrongly blocked site") { showReport = true }.buttonStyle(.bordered)
                }
                .padding(.top, 8)
            }
            .padding(24)
        }
        .background(KTTheme.morning.ignoresSafeArea())
        .sheet(isPresented: $showUnlock) { UnlockView().environmentObject(model) }
        .sheet(isPresented: $showReport) { ReportView().environmentObject(model) }
        .sheet(isPresented: $showUpgrade) { UpgradeView().environmentObject(model) }
        .sheet(isPresented: $showCustomSites) { CustomSitesView().environmentObject(model) }
        .sheet(isPresented: $showHelp) { HelplinesView() }
    }

    private var statusHeading: String {
        if model.vpnActive { return String(localized: "Protected") }
        if model.vpnConnecting { return String(localized: "Starting protection...") }
        return String(localized: "Protection paused")
    }

    @ViewBuilder
    private func trustedStatusCard(contact: Contact, status: TrustedStatus) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("Trusted person alerts").font(.headline)
            Text(trustedDescription(contact: contact, status: status))
                .font(.subheadline)
                .foregroundStyle(KTTheme.ink)
            if status == .waiting || status == .stopped || status == .notSent {
                Button(status == .notSent ? String(localized: "Try sending again") : String(localized: "Send confirmation again")) {
                    model.resendConfirmEmail()
                }
                .buttonStyle(.bordered)
            }
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(KTTheme.paper)
        .clipShape(RoundedRectangle(cornerRadius: 12))
    }

    private func trustedDescription(contact: Contact, status: TrustedStatus) -> String {
        switch status {
        case .sending: return String(localized: "Sending a confirmation email to \(contact.email).")
        case .waiting: return String(localized: "Waiting for \(contact.email) to click the confirmation link.")
        case .confirmed: return String(localized: "Alerts active for \(contact.email).")
        case .stopped: return String(localized: "\(contact.email) stopped alert emails.")
        case .limited: return String(localized: "Too many confirmation emails sent recently. Try again tomorrow.")
        case .notSent: return String(localized: "Couldn't send the confirmation email to \(contact.email).")
        }
    }

    @ViewBuilder
    private var strictEnforcementCard: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Strict device lock").font(.headline)
            #if os(macOS)
            Text("Install the KeepTomorrow Strict helper package so your Mac runs as a standard account with PF DNS blocking and browser DoH lock.")
                .font(.subheadline)
                .foregroundStyle(KTTheme.ink)
            #else
            Text("For full Strict enforcement on iPhone or iPad, supervise the device with Apple Configurator and install the Strict profile below.")
                .font(.subheadline)
                .foregroundStyle(KTTheme.ink)
            if let url = model.supervisedProfileURL() {
                ShareLink(item: url) {
                    Label("Export Strict .mobileconfig profile", systemImage: "square.and.arrow.up")
                }
                .buttonStyle(.bordered)
            }
            #endif
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(KTTheme.paper)
        .clipShape(RoundedRectangle(cornerRadius: 12))
    }
}

struct UpgradeView: View {
    @EnvironmentObject var model: ProtectionModel
    @Environment(\.dismiss) var dismiss
    @State private var target: RestrictionLevel = .standard
    @State private var mode: UnlockMode = .waitingPeriod
    @State private var pin = ""
    @State private var pinAgain = ""
    @State private var email = ""
    @State private var name = ""
    @State private var emailConsent = false

    private var needsUnlockSetup: Bool {
        !model.state.level.requiresUnlock
    }

    private var minAllowed: RestrictionLevel {
        model.state.level == .light ? .standard : .strict
    }

    private var valid: Bool {
        if !needsUnlockSetup || mode == .waitingPeriod { return true }
        let pinOk = Pin.isValid(pin) && pin == pinAgain
        let emailEmpty = email.trimmingCharacters(in: .whitespaces).isEmpty
        let emailOk = emailEmpty || (emailConsent && Contact.make(email: email, name: name) != nil)
        return pinOk && emailOk
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                Text("Upgrade restriction level").font(.title2.bold())
                LevelPickerView(selected: $target, minLevel: minAllowed)

                if needsUnlockSetup {
                    Text("Who can unlock it?").font(.headline).padding(.top, 4)
                    Picker("Unlock method", selection: $mode) {
                        Text("7-day waiting period").tag(UnlockMode.waitingPeriod)
                        Text("Trusted person (PIN)").tag(UnlockMode.trustedPerson)
                    }
                    .pickerStyle(.segmented)

                    if mode == .trustedPerson {
                        #if os(iOS)
                        SecureField("Trusted person PIN (4+ digits)", text: $pin)
                            .textFieldStyle(.roundedBorder)
                            .keyboardType(.numberPad)
                        SecureField("PIN again", text: $pinAgain)
                            .textFieldStyle(.roundedBorder)
                            .keyboardType(.numberPad)
                        Text("Optional email alerts").font(.headline).padding(.top, 4)
                        TextField("Their email address", text: $email)
                            .textFieldStyle(.roundedBorder)
                            .keyboardType(.emailAddress)
                            .textInputAutocapitalization(.never)
                            .autocorrectionDisabled()
                        #else
                        SecureField("Trusted person PIN (4+ digits)", text: $pin)
                            .textFieldStyle(.roundedBorder)
                        SecureField("PIN again", text: $pinAgain)
                            .textFieldStyle(.roundedBorder)
                        Text("Optional email alerts").font(.headline).padding(.top, 4)
                        TextField("Their email address", text: $email)
                            .textFieldStyle(.roundedBorder)
                        #endif
                        TextField("Your first name (optional)", text: $name)
                            .textFieldStyle(.roundedBorder)
                        if !email.trimmingCharacters(in: .whitespaces).isEmpty {
                            Toggle("I agree that this device sends lock alerts and daily check-ins to KeepTomorrow's server.", isOn: $emailConsent)
                        }
                    }
                } else {
                    Text("Your existing unlock settings and categories stay unchanged.")
                        .font(.caption)
                        .foregroundStyle(KTTheme.sky)
                }

                HStack {
                    Button("Cancel") { dismiss() }.buttonStyle(.bordered)
                    Button(String(localized: "Upgrade to \(target.localizedTitle)")) {
                        let contact = (needsUnlockSetup && mode == .trustedPerson && emailConsent)
                            ? Contact.make(email: email, name: name)
                            : nil
                        Task {
                            await model.upgrade(
                                to: target,
                                mode: needsUnlockSetup ? mode : nil,
                                pin: (needsUnlockSetup && mode == .trustedPerson) ? pin : nil,
                                contact: contact
                            )
                            dismiss()
                        }
                    }
                    .buttonStyle(.borderedProminent)
                    .disabled(!valid)
                }
            }
            .padding(24)
        }
        .background(KTTheme.morning.ignoresSafeArea())
        .onAppear {
            target = minAllowed
        }
    }
}

struct UnlockView: View {
    @EnvironmentObject var model: ProtectionModel
    @Environment(\.dismiss) var dismiss
    @State private var pin = ""
    @State private var approved = false
    @State private var pinError: String?
    @State private var downgradeTarget: RestrictionLevel = .light
    @State private var showHelp = false

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                if approved || Unlock.isReady(model.state, now: Date()) {
                    Text("Unlocked").font(.title2.bold())
                    Text("Choose one action. After that, KeepTomorrow locks again.")
                    if !model.state.categories.isEmpty {
                        Button("Switch off extra categories") {
                            model.clearCategories()
                            dismiss()
                        }
                        .buttonStyle(.bordered)
                    }
                    if !model.state.customDomains.isEmpty {
                        Button("Clear custom blocked sites") {
                            model.clearCustomDomains()
                            dismiss()
                        }
                        .buttonStyle(.bordered)
                    }
                    if model.state.level > .light {
                        let maxDown: RestrictionLevel = model.state.level == .strict ? .standard : .light
                        LevelPickerView(selected: $downgradeTarget, maxLevel: maxDown)
                        Button(String(localized: "Downgrade to \(downgradeTarget.localizedTitle)")) {
                            Task {
                                await model.downgrade(to: downgradeTarget)
                                dismiss()
                            }
                        }
                        .buttonStyle(.borderedProminent)
                    }
                    Button("Remove the lock", role: .destructive) {
                        Task {
                            await model.removeLock()
                            dismiss()
                        }
                    }
                    .buttonStyle(.bordered)
                } else {
                    Text("Unlock").font(.title2.bold())
                    if model.state.mode == .trustedPerson {
                        #if os(iOS)
                        SecureField("Trusted person PIN", text: $pin)
                            .textFieldStyle(.roundedBorder)
                            .keyboardType(.numberPad)
                        #else
                        SecureField("Trusted person PIN", text: $pin).textFieldStyle(.roundedBorder)
                        #endif
                        if let pinError { Text(pinError).foregroundStyle(KTTheme.error) }
                        Button("Unlock with PIN") {
                            switch model.tryPin(pin) {
                            case .ok: approved = true
                            case .wrong: pinError = String(localized: "Wrong PIN.")
                            case .tryLater(let secs):
                                let waitSeconds = max(1, Int(ceil(secs)))
                                pinError = String(localized: "Too many wrong tries. Wait \(waitSeconds) seconds.")
                            }
                            pin = ""
                        }
                        .buttonStyle(.borderedProminent)
                    }
                    if let ready = Unlock.readyAt(model.state) {
                        let openDate = ready.formatted(date: .abbreviated, time: .shortened)
                        Text(String(localized: "Unlock requested. Opens on \(openDate)."))
                        Button("Cancel request") { model.cancelUnlock() }.buttonStyle(.bordered)
                    } else {
                        let waitDays = Unlock.waitingDays(for: model.state.mode)
                        Text(String(localized: "Waiting period: \(waitDays) days."))
                        Button("Ask for an unlock") { model.requestUnlock() }.buttonStyle(.bordered)
                    }
                    Button("Need someone to talk to? Free help") { showHelp = true }.buttonStyle(.bordered)
                }
                Button("Close") { dismiss() }.buttonStyle(.bordered)
            }
            .padding(24)
        }
        .background(KTTheme.morning.ignoresSafeArea())
        .sheet(isPresented: $showHelp) { HelplinesView() }
    }
}

struct CustomSitesView: View {
    @EnvironmentObject var model: ProtectionModel
    @Environment(\.dismiss) var dismiss
    @State private var site = ""
    @State private var feedback: String?
    @State private var isError = false

    private var needsUnlock: Bool { model.state.level.requiresUnlock }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text("Custom blocked sites").font(.title2.bold())
                Text("Add gambling sites or mirrors that aren't blocked yet. Saved only on this device.")
                #if os(iOS)
                TextField("Site, for example example.com", text: $site)
                    .textFieldStyle(.roundedBorder)
                    .keyboardType(.URL)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                #else
                TextField("Site, for example example.com", text: $site).textFieldStyle(.roundedBorder)
                #endif
                Button("Block this site") {
                    switch model.addCustomDomain(site) {
                    case .added(let domain):
                        site = ""
                        isError = false
                        feedback = String(localized: "Blocked \(domain).")
                    case .alreadyPresent(let domain):
                        isError = true
                        feedback = String(localized: "\(domain) is already on your list.")
                    case .limitReached:
                        isError = true
                        feedback = String(localized: "You've reached the limit of \(String(CustomDomains.maxCount)) custom sites.")
                    case .invalid:
                        break
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(CustomDomains.parse(site) == nil)

                if let feedback {
                    Text(feedback).foregroundStyle(isError ? KTTheme.error : KTTheme.ink)
                }

                Text(
                    needsUnlock
                        ? String(localized: "New sites are blocked right away. Removing one needs an unlock first.")
                        : String(localized: "New sites are blocked right away and can be removed anytime.")
                )
                .font(.caption)
                .foregroundStyle(KTTheme.sky)

                if model.state.customDomains.isEmpty {
                    Text("No custom sites added yet.")
                        .font(.subheadline)
                        .foregroundStyle(KTTheme.sky)
                } else {
                    ForEach(model.state.customDomains, id: \.self) { domain in
                        HStack {
                            Text(domain)
                            Spacer()
                            Button("Remove") {
                                if model.removeCustomDomain(domain, approved: !needsUnlock) {
                                    isError = false
                                    feedback = String(localized: "Removed \(domain).")
                                } else {
                                    isError = true
                                    feedback = String(localized: "Removing a custom blocked site needs an unlock first.")
                                }
                            }
                            .buttonStyle(.bordered)
                        }
                    }
                }

                Button("Close") { dismiss() }.buttonStyle(.bordered)
            }
            .padding(24)
        }
        .background(KTTheme.morning.ignoresSafeArea())
    }
}

struct ReportView: View {
    @EnvironmentObject var model: ProtectionModel
    @Environment(\.dismiss) var dismiss
    @State private var site = ""
    @State private var feedback: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Report a wrongly blocked site").font(.title2.bold())
            #if os(iOS)
            TextField("Site, for example example.com", text: $site)
                .textFieldStyle(.roundedBorder)
                .keyboardType(.URL)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
            #else
            TextField("Site, for example example.com", text: $site).textFieldStyle(.roundedBorder)
            #endif
            Text("Only the site name is sent. Our server keeps no IP addresses.").font(.caption).foregroundStyle(KTTheme.sky)
            if let feedback { Text(feedback) }
            HStack {
                Button("Close") { dismiss() }.buttonStyle(.bordered)
                Button("Send report") {
                    Task {
                        let ok = await model.reportSite(site)
                        feedback = ok
                            ? String(localized: "Thank you. We'll check it.")
                            : String(localized: "Couldn't send the report. Try again later.")
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(Reports.domain(from: site) == nil)
            }
        }
        .padding(24)
        .background(KTTheme.morning.ignoresSafeArea())
    }
}
