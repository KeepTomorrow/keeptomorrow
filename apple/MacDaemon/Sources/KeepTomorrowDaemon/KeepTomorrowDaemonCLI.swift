import Foundation
import KeepTomorrowCore
import MacDaemonLib

/// Root helper daemon for macOS Strict mode.
/// Installed via signed/notarized .pkg outside the Mac App Store.
@main
struct KeepTomorrowDaemonCLI {
    static func main() {
        let args = Array(CommandLine.arguments.dropFirst())
        guard let command = args.first else {
            printUsage()
            exit(1)
        }

        switch command {
        case "--version":
            print("KeepTomorrowDaemon 1.0.0")
        case "--apply-network":
            do {
                try applyNetworkRules()
                print("Network rules and browser DoH policies applied.")
            } catch {
                fputs("Failed to apply network rules: \(error)\n", stderr)
                exit(1)
            }
        case "--clear-network":
            clearNetworkRules()
            print("Network rules and browser DoH policies cleared.")
        case "--lock":
            guard args.count >= 2 else {
                fputs("Usage: KeepTomorrowDaemon --lock <username> [waitingDays]\n", stderr)
                exit(1)
            }
            let user = args[1]
            let defaultDays = Unlock.waitingDays(for: .waitingPeriod)
            let days = args.count >= 3 ? (Int(args[2]) ?? defaultDays) : defaultDays
            do {
                let code = StrictEnforcer.generateRecoveryCode()
                guard let commands = StrictEnforcer.lockCommands(username: user, recoveryPassword: code) else {
                    fputs("Invalid username.\n", stderr)
                    exit(1)
                }
                try applyNetworkRules()
                for cmd in commands {
                    try run(cmd)
                }
                try writeHeartbeat(user: user, waitingDays: days)
                print("Strict lock active for \(user).")
                print("Recovery admin account: \(StrictEnforcer.adminAccountName)")
                print("Write down this recovery code and keep it somewhere safe: \(code)")
            } catch {
                fputs("Failed to engage Strict lock: \(error)\n", stderr)
                exit(1)
            }
        case "--unlock":
            guard args.count >= 2 else {
                fputs("Usage: KeepTomorrowDaemon --unlock <username>\n", stderr)
                exit(1)
            }
            let user = args[1]
            do {
                guard let commands = StrictEnforcer.unlockCommands(username: user) else {
                    fputs("Invalid username.\n", stderr)
                    exit(1)
                }
                for cmd in commands {
                    try run(cmd)
                }
                clearNetworkRules()
                try? FileManager.default.removeItem(atPath: StrictEnforcer.heartbeatPath)
                print("Strict lock removed and admin rights restored for \(user).")
            } catch {
                fputs("Failed to unlock Strict mode: \(error)\n", stderr)
                exit(1)
            }
        case "--beat":
            guard args.count >= 2 else {
                fputs("Usage: KeepTomorrowDaemon --beat <username> [waitingDays]\n", stderr)
                exit(1)
            }
            let user = args[1]
            let defaultDays = Unlock.waitingDays(for: .waitingPeriod)
            let days = args.count >= 3 ? (Int(args[2]) ?? defaultDays) : defaultDays
            do {
                try writeHeartbeat(user: user, waitingDays: days)
            } catch {
                fputs("Failed to write heartbeat: \(error)\n", stderr)
                exit(1)
            }
        default:
            printUsage()
            exit(1)
        }
    }

    private static func applyNetworkRules() throws {
        let fm = FileManager.default
        let anchorURL = URL(fileURLWithPath: StrictEnforcer.pfAnchorPath)
        try fm.createDirectory(at: anchorURL.deletingLastPathComponent(), withIntermediateDirectories: true)
        try StrictEnforcer.pfAnchorRules().write(to: anchorURL, atomically: true, encoding: .utf8)
        try run(["/sbin/pfctl", "-a", StrictEnforcer.pfAnchorName, "-f", StrictEnforcer.pfAnchorPath])
        try? run(["/sbin/pfctl", "-e"])

        let prefsDir = URL(fileURLWithPath: StrictEnforcer.managedPreferencesDirectory, isDirectory: true)
        try fm.createDirectory(at: prefsDir, withIntermediateDirectories: true)
        for (name, data) in try StrictEnforcer.browserPolicyPlists() {
            try data.write(to: prefsDir.appendingPathComponent(name), options: .atomic)
        }
    }

    private static func clearNetworkRules() {
        try? run(["/sbin/pfctl", "-a", StrictEnforcer.pfAnchorName, "-F", "all"])
        try? FileManager.default.removeItem(atPath: StrictEnforcer.pfAnchorPath)
        let prefsDir = URL(fileURLWithPath: StrictEnforcer.managedPreferencesDirectory, isDirectory: true)
        for name in ["com.google.Chrome.plist", "com.microsoft.Edge.plist", "com.brave.Browser.plist", "org.mozilla.firefox.plist"] {
            try? FileManager.default.removeItem(at: prefsDir.appendingPathComponent(name))
        }
    }

    private static func writeHeartbeat(user: String, waitingDays: Int) throws {
        let dir = URL(fileURLWithPath: StrictEnforcer.supportDirectory, isDirectory: true)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let hb = StrictEnforcer.Heartbeat(user: user, updatedAt: Date(), waitingDays: waitingDays)
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        let data = try encoder.encode(hb)
        try data.write(to: URL(fileURLWithPath: StrictEnforcer.heartbeatPath), options: .atomic)
    }

    private static func run(_ args: [String]) throws {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: args[0])
        proc.arguments = Array(args.dropFirst())
        try proc.run()
        proc.waitUntilExit()
        if proc.terminationStatus != 0 {
            throw NSError(domain: "KeepTomorrowDaemon", code: Int(proc.terminationStatus),
                          userInfo: [NSLocalizedDescriptionKey: "Command failed: \(args[0])"])
        }
    }

    private static func printUsage() {
        print("""
        KeepTomorrowDaemon (macOS Strict helper)
          --lock <user> [days]   Create recovery admin, demote user, apply PF + DoH policies
          --unlock <user>        Restore user to admin, remove recovery admin, clear PF + policies
          --apply-network        Apply PF DNS/DoH blocking and browser managed preferences
          --clear-network        Remove PF rules and browser managed preferences
          --beat <user> [days]   Refresh offline safety-net heartbeat
          --version              Print version
        """)
    }
}
