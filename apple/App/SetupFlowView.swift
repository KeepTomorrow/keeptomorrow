import KeepTomorrowCore
import SwiftUI

struct SetupFlowView: View {
    @EnvironmentObject var model: ProtectionModel
    @State private var level: RestrictionLevel = .standard
    @State private var mode: UnlockMode = .waitingPeriod
    @State private var pin = ""
    @State private var pinAgain = ""
    @State private var email = ""
    @State private var name = ""
    @State private var emailConsent = false
    @State private var categories: Set<BlockCategory> = []
    @State private var step = 0

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                if step == 0 {
                    Text("Choose your restriction level").font(.title2.bold())
                    Text("Every level is free. You can always upgrade later; downgrading requires an unlock.")
                        .foregroundStyle(KTTheme.sky)
                    LevelPickerView(selected: $level)
                    Button("Continue with \(level.title)") {
                        step = level.requiresUnlock ? 1 : 2
                    }
                    .buttonStyle(.borderedProminent)
                } else if step == 1 {
                    Text("Who can unlock it?").font(.title2.bold())
                    Picker("Unlock method", selection: $mode) {
                        Text("7-day waiting period").tag(UnlockMode.waitingPeriod)
                        Text("Trusted person (PIN)").tag(UnlockMode.trustedPerson)
                    }
                    .pickerStyle(.segmented)
                    if mode == .trustedPerson {
                        SecureField("Trusted person PIN (4+ digits)", text: $pin)
                            .textFieldStyle(.roundedBorder)
                        SecureField("PIN again", text: $pinAgain)
                            .textFieldStyle(.roundedBorder)
                        Text("Optional email alerts").font(.headline).padding(.top, 6)
                        TextField("Their email address", text: $email)
                            .textFieldStyle(.roundedBorder)
                        TextField("Your first name (optional)", text: $name)
                            .textFieldStyle(.roundedBorder)
                        if !email.trimmingCharacters(in: .whitespaces).isEmpty {
                            Toggle("I agree that this device sends lock alerts and daily check-ins to KeepTomorrow's server.", isOn: $emailConsent)
                        }
                    }
                    HStack {
                        Button("Back") { step = 0 }.buttonStyle(.bordered)
                        Button("Continue") { step = 2 }
                            .buttonStyle(.borderedProminent)
                            .disabled(!modeValid)
                    }
                } else {
                    Text("Block more?").font(.title2.bold())
                    Text("Gambling is always blocked. Choose any optional categories:")
                    ForEach(BlockCategory.allCases, id: \.self) { category in
                        Toggle(isOn: Binding(
                            get: { categories.contains(category) },
                            set: { on in if on { categories.insert(category) } else { categories.remove(category) } }
                        )) {
                            VStack(alignment: .leading) {
                                Text(category.title).fontWeight(.semibold)
                                Text(category.description).font(.caption).foregroundStyle(KTTheme.sky)
                            }
                        }
                    }
                    HStack {
                        Button("Back") { step = level.requiresUnlock ? 1 : 0 }.buttonStyle(.bordered)
                        Button(level.requiresUnlock ? "Lock now" : "Turn on Light protection") {
                            let contact = emailConsent ? Contact.make(email: email, name: name) : nil
                            Task {
                                await model.activate(
                                    level: level,
                                    mode: mode,
                                    pin: mode == .trustedPerson ? pin : nil,
                                    contact: contact,
                                    categories: Array(categories)
                                )
                            }
                        }
                        .buttonStyle(.borderedProminent)
                    }
                }
            }
            .padding(24)
        }
        .background(KTTheme.morning.ignoresSafeArea())
    }

    private var modeValid: Bool {
        if mode == .waitingPeriod { return true }
        let pinOk = Pin.isValid(pin) && pin == pinAgain
        let emailEmpty = email.trimmingCharacters(in: .whitespaces).isEmpty
        let emailOk = emailEmpty || (emailConsent && Contact.make(email: email, name: name) != nil)
        return pinOk && emailOk
    }
}
