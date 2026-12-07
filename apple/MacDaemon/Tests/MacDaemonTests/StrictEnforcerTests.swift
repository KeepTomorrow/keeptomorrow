import Foundation
import XCTest
@testable import MacDaemonLib

final class StrictEnforcerTests: XCTestCase {
    func testPfRulesBlockDirectDnsDotAndDohForNonRoot() {
        let rules = StrictEnforcer.pfAnchorRules()
        XCTAssertTrue(rules.contains("table <kt_doh>"))
        XCTAssertTrue(rules.contains("1.1.1.1"))
        XCTAssertTrue(rules.contains("8.8.8.8"))
        XCTAssertTrue(rules.contains("pass out quick proto { tcp udp } to any port { 53 853 } user root"))
        XCTAssertTrue(rules.contains("block drop out quick proto { tcp udp } to any port { 53 853 }"))
        XCTAssertTrue(rules.contains("block drop out quick proto tcp to <kt_doh> port 443"))
    }

    func testBrowserPolicyPlistsParseCleanly() throws {
        let plists = try StrictEnforcer.browserPolicyPlists()
        XCTAssertEqual(plists.count, 4)

        let chrome = try PropertyListSerialization.propertyList(from: XCTUnwrap(plists["com.google.Chrome.plist"]), format: nil) as? [String: Any]
        XCTAssertEqual(chrome?["DnsOverHttpsMode"] as? String, "off")
        XCTAssertEqual(chrome?["BuiltInDnsClientEnabled"] as? Bool, false)

        let firefox = try PropertyListSerialization.propertyList(from: XCTUnwrap(plists["org.mozilla.firefox.plist"]), format: nil) as? [String: Any]
        XCTAssertEqual(firefox?["EnterprisePoliciesEnabled"] as? Bool, true)
        let doh = firefox?["DNSOverHTTPS"] as? [String: Any]
        XCTAssertEqual(doh?["Enabled"] as? Bool, false)
        XCTAssertEqual(doh?["Locked"] as? Bool, true)
    }

    func testRecoveryCodeFormatAndUniqueness() {
        let a = StrictEnforcer.generateRecoveryCode()
        let b = StrictEnforcer.generateRecoveryCode()
        XCTAssertEqual(a.count, 24) // 20 chars + 4 dashes
        XCTAssertEqual(a.split(separator: "-").count, 5)
        XCTAssertNotEqual(a, b)
        XCTAssertFalse(a.contains("O") || a.contains("0") || a.contains("I") || a.contains("1"))
    }

    func testAccountLockOrdersAdminCreationBeforeDemotion() {
        let lock = StrictEnforcer.lockCommands(username: "alice", recoveryPassword: "ABCD-EFGH-JKLM-NPQR-STUV")
        XCTAssertEqual(lock?.count, 3)
        XCTAssertEqual(lock?[0].first, "/usr/sbin/sysadminctl")
        XCTAssertTrue(lock?[0].contains("-addUser") == true)
        XCTAssertTrue(lock?[1].contains("checkmember") == true)
        XCTAssertTrue(lock?[2].contains("-d") == true)

        XCTAssertNil(StrictEnforcer.lockCommands(username: "root", recoveryPassword: "ABCD-EFGH-JKLM-NPQR-STUV"))
        XCTAssertNil(StrictEnforcer.lockCommands(username: "alice; rm -rf /", recoveryPassword: "ABCD-EFGH-JKLM-NPQR-STUV"))
    }

    func testAccountUnlockRestoresUserBeforeDeletingRecoveryAdmin() {
        let unlock = StrictEnforcer.unlockCommands(username: "alice")
        XCTAssertEqual(unlock?.count, 3)
        XCTAssertTrue(unlock?[0].contains("-a") == true)
        XCTAssertTrue(unlock?[1].contains("checkmember") == true)
        XCTAssertTrue(unlock?[2].contains("-deleteUser") == true)
    }

    func testHeartbeatExpiryMatchesWaitingDays() {
        let start = Date(timeIntervalSince1970: 1_700_000_000)
        let hb = StrictEnforcer.Heartbeat(user: "alice", updatedAt: start, waitingDays: 7)
        XCTAssertFalse(hb.isExpired(now: start.addingTimeInterval(6 * 86_400 + 3600)))
        XCTAssertTrue(hb.isExpired(now: start.addingTimeInterval(7 * 86_400)))
    }
}
