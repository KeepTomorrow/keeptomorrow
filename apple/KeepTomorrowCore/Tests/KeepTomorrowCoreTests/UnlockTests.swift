import Foundation
import XCTest
@testable import KeepTomorrowCore

final class UnlockTests: XCTestCase {
    private let start = Date(timeIntervalSince1970: 1_767_225_600) // 2026-01-01
    private func day(_ n: Int) -> Date { start.addingTimeInterval(Double(n) * 86_400) }

    func testPinValidationMatchingAndBackoff() {
        XCTAssertTrue(Pin.isValid("0123"))
        XCTAssertFalse(Pin.isValid("123"))
        XCTAssertFalse(Pin.isValid("12a4"))

        var state = LockState(locked: true, level: .strict, mode: .trustedPerson, pinHash: Pin.create("4821", iterations: 1000))
        XCTAssertEqual(Unlock.tryPin(state: &state, pin: "1111", now: start), .wrong)
        XCTAssertEqual(Unlock.tryPin(state: &state, pin: "1111", now: start), .wrong)
        XCTAssertEqual(Unlock.tryPin(state: &state, pin: "1111", now: start), .wrong)
        if case .tryLater = Unlock.tryPin(state: &state, pin: "4821", now: start.addingTimeInterval(1)) {
            // Expected backoff even for right PIN.
        } else {
            XCTFail("Expected tryLater after 3 wrong PINs")
        }
        XCTAssertEqual(Unlock.tryPin(state: &state, pin: "4821", now: start.addingTimeInterval(31)), .ok)
        XCTAssertEqual(state.failures, 0)
    }

    func testWaitingPeriodAndTrustedEscape() {
        var waiting = LockState(locked: true, level: .standard, mode: .waitingPeriod)
        Unlock.request(state: &waiting, now: day(1))
        XCTAssertFalse(Unlock.isReady(waiting, now: day(7)))
        XCTAssertTrue(Unlock.isReady(waiting, now: day(8)))
        XCTAssertTrue(Unlock.hasLapsed(waiting, now: day(10)))

        var trusted = LockState(locked: true, level: .strict, mode: .trustedPerson)
        Unlock.request(state: &trusted, now: day(1))
        XCTAssertFalse(Unlock.isReady(trusted, now: day(30)))
        XCTAssertTrue(Unlock.isReady(trusted, now: day(31)))
    }

    func testUpgradesNeedNoUnlockAndDowngradesDo() {
        XCTAssertTrue(Unlock.isUpgrade(from: .light, to: .standard))
        XCTAssertTrue(Unlock.isUpgrade(from: .standard, to: .strict))
        XCTAssertFalse(Unlock.needsUnlockForLevel(from: .light, to: .standard))
        XCTAssertFalse(Unlock.needsUnlockForLevel(from: .standard, to: .strict))

        XCTAssertTrue(Unlock.needsUnlockForLevel(from: .strict, to: .standard))
        XCTAssertTrue(Unlock.needsUnlockForLevel(from: .strict, to: .light))
        XCTAssertTrue(Unlock.needsUnlockForLevel(from: .standard, to: .light))

        XCTAssertFalse(Unlock.needsUnlockForCategories(level: .light, current: [.crypto], wanted: []))
        XCTAssertTrue(Unlock.needsUnlockForCategories(level: .standard, current: [.crypto], wanted: []))
        XCTAssertFalse(Unlock.needsUnlockForCategories(level: .strict, current: [.crypto], wanted: [.crypto, .skins]))
    }
}
