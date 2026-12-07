import Foundation
import KeepTomorrowCore

/// Pure generators and state rules for macOS Strict mode enforcement.
/// Executed as root by the notarized KeepTomorrowDaemon LaunchDaemon (distributed outside the Mac App Store).
public enum StrictEnforcer {
    public static let adminAccountName = "KeepTomorrowAdmin"
    public static let pfAnchorName = "app.keeptomorrow"
    public static let pfAnchorPath = "/etc/pf.anchors/app.keeptomorrow"
    public static let supportDirectory = "/Library/Application Support/KeepTomorrow"
    public static let heartbeatPath = "\(supportDirectory)/heartbeat.json"
    public static let managedPreferencesDirectory = "/Library/Managed Preferences"

    /// Well-known public DoH / DoT resolver endpoints blocked for non-root users in Strict mode.
    public static let blockedDohEndpoints: [String] = [
        "1.1.1.1", "1.0.0.1",
        "2606:4700:4700::1111", "2606:4700:4700::1001",
        "8.8.8.8", "8.8.4.4",
        "2001:4860:4860::8888", "2001:4860:4860::8844",
        "9.9.9.9", "149.112.112.112",
        "2620:fe::fe", "2620:fe::9",
        "208.67.222.222", "208.67.220.220",
        "94.140.14.14", "94.140.15.15",
        "45.90.28.0/24", "45.90.30.0/24",
        "76.76.2.0/24"
    ]

    public struct Heartbeat: Codable, Equatable, Sendable {
        public let user: String
        public let updatedAt: Date
        public let waitingDays: Int

        public init(user: String, updatedAt: Date, waitingDays: Int) {
            self.user = user
            self.updatedAt = updatedAt
            self.waitingDays = max(1, waitingDays)
        }

        /// True once the daemon has stopped beating for longer than `waitingDays`.
        public func isExpired(now: Date) -> Bool {
            now.timeIntervalSince(updatedAt) >= Double(waitingDays) * 86_400
        }
    }

    /// Generates PF rules blocking direct UDP/TCP 53, DoT 853, and public DoH endpoints for non-root users.
    /// Root (KeepTomorrow's local DNS daemon) and loopback traffic remain allowed.
    public static func pfAnchorRules() -> String {
        var lines: [String] = [
            "# Managed by KeepTomorrow Strict mode. Removed automatically on unlock or downgrade.",
            "table <kt_doh> const { \(blockedDohEndpoints.joined(separator: ", ")) }",
            "pass quick on lo0 all",
            "pass out quick proto { tcp udp } to any port { 53 853 } user root",
            "block drop out quick proto { tcp udp } to any port { 53 853 }",
            "pass out quick proto tcp to <kt_doh> port 443 user root",
            "block drop out quick proto tcp to <kt_doh> port 443"
        ]
        return lines.joined(separator: "\n") + "\n"
    }

    /// Managed preference plist files disabling DNS-over-HTTPS in major macOS browsers so queries use system DNS.
    public static func browserPolicyPlists() throws -> [String: Data] {
        let chromium: [String: Any] = [
            "DnsOverHttpsMode": "off",
            "BuiltInDnsClientEnabled": false
        ]
        let firefox: [String: Any] = [
            "EnterprisePoliciesEnabled": true,
            "DNSOverHTTPS": [
                "Enabled": false,
                "Locked": true
            ]
        ]

        let chromiumData = try PropertyListSerialization.data(fromPropertyList: chromium, format: .xml, options: 0)
        let firefoxData = try PropertyListSerialization.data(fromPropertyList: firefox, format: .xml, options: 0)

        return [
            "com.google.Chrome.plist": chromiumData,
            "com.microsoft.Edge.plist": chromiumData,
            "com.brave.Browser.plist": chromiumData,
            "org.mozilla.firefox.plist": firefoxData
        ]
    }

    /// Generates a 20-character recovery password grouped as XXXX-XXXX-XXXX-XXXX-XXXX (no ambiguous O/0/I/1).
    public static func generateRecoveryCode() -> String {
        let alphabet = Array("ABCDEFGHJKLMNPQRSTUVWXYZ23456789")
        var rng = SystemRandomNumberGenerator()
        var raw: [Character] = []
        raw.reserveCapacity(20)
        for _ in 0..<20 {
            let idx = Int(rng.next() % UInt64(alphabet.count))
            raw.append(alphabet[idx])
        }
        return stride(from: 0, to: 20, by: 4)
            .map { String(raw[$0..<($0 + 4)]) }
            .joined(separator: "-")
    }

    public static func isValidUnixUsername(_ username: String) -> Bool {
        guard !username.isEmpty, username.count <= 64, username != "root", username != adminAccountName else {
            return false
        }
        return username.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "_" || $0 == "-" || $0 == ".") }
    }

    /// Ordered shell commands to engage Strict account lock.
    /// Safety rule: create and verify `KeepTomorrowAdmin` as admin BEFORE removing `username` from `admin`.
    public static func lockCommands(username: String, recoveryPassword: String) -> [[String]]? {
        guard isValidUnixUsername(username), recoveryPassword.count >= 16 else { return nil }
        return [
            ["/usr/sbin/sysadminctl", "-addUser", adminAccountName, "-fullName", "KeepTomorrow Recovery Admin", "-password", recoveryPassword, "-admin"],
            ["/usr/sbin/dseditgroup", "-o", "checkmember", "-m", adminAccountName, "admin"],
            ["/usr/sbin/dseditgroup", "-o", "edit", "-d", username, "-t", "user", "admin"]
        ]
    }

    /// Ordered shell commands to restore admin rights on unlock or downgrade.
    /// Safety rule: restore `username` to `admin` and verify BEFORE deleting `KeepTomorrowAdmin`.
    public static func unlockCommands(username: String) -> [[String]]? {
        guard isValidUnixUsername(username) else { return nil }
        return [
            ["/usr/sbin/dseditgroup", "-o", "edit", "-a", username, "-t", "user", "admin"],
            ["/usr/sbin/dseditgroup", "-o", "checkmember", "-m", username, "admin"],
            ["/usr/sbin/sysadminctl", "-deleteUser", adminAccountName]
        ]
    }
}
