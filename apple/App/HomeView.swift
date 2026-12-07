import KeepTomorrowCore
import SwiftUI

struct HomeView: View {
    @EnvironmentObject var model: ProtectionModel
    @State private var showUnlock = false
    @State private var showUpgrade = false
    @State private var showReport = false
    @State private var upgradeTarget: RestrictionLevel = .standard
    @State private var errorNote: String?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                Text(model.vpnActive ? "Protected" : "Protection paused")
                    .font(.largeTitle.bold())
                    .foregroundStyle(KTTheme.ink)
                Text("Gambling sites are blocked on this device. Restriction level: \(model.state.level.title).")

                if let msg = model.message ?? errorNote {
                    Text(msg).foregroundStyle(KTTheme.error)
                }

                if !model.vpnActive {
                    Button("Start local DNS filter") {
                        Task { await model.startVpn() }
                    }
                    .buttonStyle(.borderedProminent)
                }

                Text("Also block").font(.headline).padding(.top, 6)
                ForEach(Category.allCases, id: \.self) { category in
                    let isOn = model.state.categories.contains(category)
                    Toggle(isOn: Binding(
                        get: { isOn },
                        set: { wantOn in
                            if !model.setCategory(category, on: wantOn) {
                                errorNote = "Switching off a category needs an unlock first."
                            } else {
                                errorNote = nil
                            }
                        }
                    )) {
                        VStack(alignment: .leading) {
                            Text(category.title).fontWeight(.semibold)
                            Text(category.description).font(.caption).foregroundStyle(KTTheme.sky)
                        }
                    }
                }

                VStack(alignment: .leading, spacing: 10) {
                    if model.state.level < .strict {
                        Button(model.state.level == .light ? "Upgrade restriction level" : "Upgrade to Strict") {
                            upgradeTarget = model.state.level == .light ? .standard : .strict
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
                    Button("Report a wrongly blocked site") { showReport = true }.buttonStyle(.bordered)
                }
                .padding(.top, 8)
            }
            .padding(24)
        }
        .background(KTTheme.morning.ignoresSafeArea())
        .sheet(isPresented: $showUnlock) { UnlockView().environmentObject(model) }
        .sheet(isPresented: $showReport) { ReportView().environmentObject(model) }
        .sheet(isPresented: $showUpgrade) {
            VStack(alignment: .leading, spacing: 16) {
                Text("Upgrade restriction level").font(.title2.bold())
                LevelPickerView(
                    selected: $upgradeTarget,
                    minLevel: model.state.level == .light ? .standard : .strict
                )
                HStack {
                    Button("Cancel") { showUpgrade = false }.buttonStyle(.bordered)
                    Button("Upgrade to \(upgradeTarget.title)") {
                        Task {
                            await model.upgrade(to: upgradeTarget)
                            showUpgrade = false
                        }
                    }
                    .buttonStyle(.borderedProminent)
                }
            }
            .padding(24)
            .background(KTTheme.morning.ignoresSafeArea())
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
                    if model.state.level > .light {
                        let maxDown: RestrictionLevel = model.state.level == .strict ? .standard : .light
                        LevelPickerView(selected: $downgradeTarget, maxLevel: maxDown)
                        Button("Downgrade to \(downgradeTarget.title)") {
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
                        SecureField("Trusted person PIN", text: $pin).textFieldStyle(.roundedBorder)
                        if let pinError { Text(pinError).foregroundStyle(KTTheme.error) }
                        Button("Unlock with PIN") {
                            switch model.tryPin(pin) {
                            case .ok: approved = true
                            case .wrong: pinError = "Wrong PIN."
                            case .tryLater(let secs): pinError = "Too many wrong tries. Wait \(Int(ceil(secs)))s."
                            }
                            pin = ""
                        }
                        .buttonStyle(.borderedProminent)
                    }
                    if let ready = Unlock.readyAt(model.state) {
                        Text("Unlock requested. Opens on \(ready.formatted(date: .abbreviated, time: .shortened)).")
                        Button("Cancel request") { model.cancelUnlock() }.buttonStyle(.bordered)
                    } else {
                        Text("Waiting period: \(Unlock.waitingDays(for: model.state.mode)) days.")
                        Button("Ask for an unlock") { model.requestUnlock() }.buttonStyle(.bordered)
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
            TextField("Site, for example example.com", text: $site).textFieldStyle(.roundedBorder)
            Text("Only the site name is sent. Our server keeps no IP addresses.").font(.caption).foregroundStyle(KTTheme.sky)
            if let feedback { Text(feedback) }
            HStack {
                Button("Close") { dismiss() }.buttonStyle(.bordered)
                Button("Send report") {
                    Task {
                        let ok = await model.reportSite(site)
                        feedback = ok ? "Thank you. We'll check it." : "Couldn't send the report. Try again later."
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
