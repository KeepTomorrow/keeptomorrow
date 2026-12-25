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
                    Button(String(localized: "Continue with \(level.localizedTitle)")) {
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
                        pinField("Trusted person PIN (4+ digits)", text: $pin)
                        pinField("PIN again", text: $pinAgain)
                        Text("Optional email alerts").font(.headline).padding(.top, 6)
                        emailField("Their email address", text: $email)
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
                    if !model.availableCategories.isEmpty {
                        Text("Block more?").font(.title2.bold())
                        Text("Gambling is always blocked. Choose any optional categories:")
                        ForEach(model.availableCategories, id: \.self) { category in
                            Toggle(isOn: Binding(
                                get: { categories.contains(category) },
                                set: { on in if on { categories.insert(category) } else { categories.remove(category) } }
                            )) {
                                VStack(alignment: .leading) {
                                    Text(category.localizedTitle).fontWeight(.semibold)
                                    Text(category.localizedDescription).font(.caption).foregroundStyle(KTTheme.sky)
                                }
                            }
                        }
                    } else {
                        Text("Ready to start").font(.title2.bold())
                        Text("Gambling sites will be blocked locally on this device using a local DNS filter.")
                    }
                    HStack {
                        Button("Back") { step = level.requiresUnlock ? 1 : 0 }.buttonStyle(.bordered)
                        Button(activateLabel) {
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
                        .disabled(model.activating)
                    }
                }
            }
            .padding(24)
        }
        .background(KTTheme.morning.ignoresSafeArea())
    }

    private var activateLabel: String {
        if model.activating { return String(localized: "Starting...") }
        return level.requiresUnlock ? String(localized: "Lock now") : String(localized: "Turn on Light protection")
    }

    private var modeValid: Bool {
        if mode == .waitingPeriod { return true }
        let pinOk = Pin.isValid(pin) && pin == pinAgain
        let emailEmpty = email.trimmingCharacters(in: .whitespaces).isEmpty
        let emailOk = emailEmpty || (emailConsent && Contact.make(email: email, name: name) != nil)
        return pinOk && emailOk
    }

    @ViewBuilder
    private func pinField(_ placeholder: LocalizedStringKey, text: Binding<String>) -> some View {
        #if os(iOS)
        SecureField(placeholder, text: text)
            .textFieldStyle(.roundedBorder)
            .keyboardType(.numberPad)
        #else
        SecureField(placeholder, text: text)
            .textFieldStyle(.roundedBorder)
        #endif
    }

    @ViewBuilder
    private func emailField(_ placeholder: LocalizedStringKey, text: Binding<String>) -> some View {
        #if os(iOS)
        TextField(placeholder, text: text)
            .textFieldStyle(.roundedBorder)
            .keyboardType(.emailAddress)
            .textInputAutocapitalization(.never)
            .autocorrectionDisabled()
        #else
        TextField(placeholder, text: text)
            .textFieldStyle(.roundedBorder)
        #endif
    }
}
