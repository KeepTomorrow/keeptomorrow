import KeepTomorrowCore
import SwiftUI

@main
struct KeepTomorrowApp: App {
    @StateObject private var model = ProtectionModel()

    var body: some Scene {
        WindowGroup {
            RootView()
                .environmentObject(model)
                .tint(KTTheme.sky)
                .preferredColorScheme(.light)
        }
        #if os(macOS)
        .defaultSize(width: 640, height: 700)
        #endif
    }
}

struct RootView: View {
    @EnvironmentObject var model: ProtectionModel
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        NavigationStack {
            if !model.welcomed {
                WelcomeView()
            } else if !model.state.locked {
                SetupFlowView()
            } else {
                HomeView()
            }
        }
        .background(KTTheme.morning.ignoresSafeArea())
        .onChange(of: scenePhase) { _, phase in
            if phase == .active {
                Task { await model.onForeground() }
            }
        }
    }
}

struct WelcomeView: View {
    @EnvironmentObject var model: ProtectionModel
    @State private var agreed = false

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                Text(verbatim: "KeepTomorrow")
                    .font(.largeTitle.weight(.bold))
                    .foregroundStyle(KTTheme.ink)
                Text("A free gambling blocker as strict as you choose. It blocks over 700,000 gambling sites locally on this device.")
                section("Choose your level",
                        "Pick Light for a simple filter, Standard for a 7-day wait or trusted-person PIN, or Strict for our full device lock. Every level is free.")
                section("Upgrade anytime",
                        "You can always move up to a stricter level right away. Downgrading from Standard or Strict requires your unlock.")
                section("Private",
                        "Domain checks run locally on your device. KeepTomorrow never keeps a browsing history.")
                Toggle("This is my own device, and I understand how KeepTomorrow works.", isOn: $agreed)
                    .padding(.top, 8)
                Button("Continue") { model.completeWelcome() }
                    .buttonStyle(.borderedProminent)
                    .disabled(!agreed)
            }
            .padding(24)
        }
        .background(KTTheme.morning.ignoresSafeArea())
    }

    private func section(_ title: LocalizedStringKey, _ body: LocalizedStringKey) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).font(.headline).foregroundStyle(KTTheme.ink)
            Text(body).foregroundStyle(KTTheme.ink)
        }
    }
}
