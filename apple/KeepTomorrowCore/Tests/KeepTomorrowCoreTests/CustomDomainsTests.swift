import Foundation
import XCTest
@testable import KeepTomorrowCore

final class CustomDomainsTests: XCTestCase {
    func testParsesDomainsAndRejectsKeepTomorrow() {
        XCTAssertEqual(CustomDomains.parse("mirror-site.example"), "mirror-site.example")
        XCTAssertEqual(CustomDomains.parse("  https://WWW.Mirror-Site.Example/play?a=1 "), "www.mirror-site.example")
        XCTAssertNil(CustomDomains.parse(""))
        XCTAssertNil(CustomDomains.parse("localhost"))
        XCTAssertNil(CustomDomains.parse("keeptomorrow.app"))
        XCTAssertNil(CustomDomains.parse("https://api.keeptomorrow.app/v1"))
        XCTAssertEqual(CustomDomains.parse("notkeeptomorrow.app"), "notkeeptomorrow.app")
    }

    func testRemovalRequiresUnlockAtStandardAndStrict() {
        XCTAssertFalse(CustomDomains.needsUnlock(level: .light, current: ["a.example"], wanted: []))
        XCTAssertTrue(CustomDomains.needsUnlock(level: .standard, current: ["a.example"], wanted: []))
        XCTAssertTrue(CustomDomains.needsUnlock(level: .strict, current: ["a.example", "b.example"], wanted: ["a.example"]))
        XCTAssertFalse(CustomDomains.needsUnlock(level: .strict, current: ["a.example"], wanted: ["a.example", "b.example"]))
    }

    func testProtectedDaysCountsWholeDaysSafely() {
        let start = Date(timeIntervalSince1970: 1_767_225_600)
        XCTAssertEqual(LockState(locked: true, lockedAt: nil).protectedDays(now: start), 0)
        XCTAssertEqual(LockState(locked: true, lockedAt: start).protectedDays(now: start.addingTimeInterval(23 * 3600)), 0)
        XCTAssertEqual(LockState(locked: true, lockedAt: start).protectedDays(now: start.addingTimeInterval(86_400)), 1)
        XCTAssertEqual(LockState(locked: true, lockedAt: start).protectedDays(now: start.addingTimeInterval(14 * 86_400 + 50)), 14)
        XCTAssertEqual(LockState(locked: true, lockedAt: start).protectedDays(now: start.addingTimeInterval(-3600)), 0)
    }

    func testLegacyLockStateJsonDecodesWithoutNewFields() throws {
        let legacyJSON = Data("""
        {"locked":true,"level":"standard","mode":"waitingPeriod","failures":0,"categories":["crypto"]}
        """.utf8)
        let decoded = try JSONDecoder().decode(LockState.self, from: legacyJSON)
        XCTAssertTrue(decoded.locked)
        XCTAssertEqual(decoded.level, .standard)
        XCTAssertEqual(decoded.categories, [.crypto])
        XCTAssertNil(decoded.lockedAt)
        XCTAssertEqual(decoded.customDomains, [])
    }

    func testCustomDomainsMergeIntoBlocklist() {
        let base = Blocklist.parsePlain(["base-casino.example"])
        let merged = base.merging(Blocklist.parsePlain(["custom-mirror.example"]))
        XCTAssertTrue(merged.isBlocked("base-casino.example"))
        XCTAssertTrue(merged.isBlocked("custom-mirror.example"))
        XCTAssertTrue(merged.isBlocked("m.custom-mirror.example"))
        XCTAssertFalse(merged.isBlocked("whatsapp.com"))
    }
}
