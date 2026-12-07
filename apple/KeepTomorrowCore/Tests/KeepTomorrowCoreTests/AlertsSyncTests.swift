import Foundation
import XCTest
@testable import KeepTomorrowCore

private actor FakeTransport: AlertsTransport {
    var calls: [String] = []
    var confirmed: Bool? = false

    func setConfirmed(_ value: Bool?) { confirmed = value }

    func register(platform: KeepTomorrowApi.Platform, mode: UnlockMode) async throws -> KeepTomorrowApi.DeviceCredentials {
        calls.append("register:\(platform.rawValue)")
        return KeepTomorrowApi.DeviceCredentials(id: "dev-1", secret: String(repeating: "a", count: 64))
    }

    func setTrusted(device: KeepTomorrowApi.DeviceCredentials, contact: Contact) async throws {
        calls.append("trusted:\(contact.email)")
    }

    func checkIn(device: KeepTomorrowApi.DeviceCredentials) async throws {
        calls.append("checkIn")
    }

    func confirmedStatus(device: KeepTomorrowApi.DeviceCredentials) async throws -> Bool? {
        confirmed
    }

    func unlockRequested(device: KeepTomorrowApi.DeviceCredentials, days: Int) async throws {
        calls.append("unlock:\(days)")
    }

    func unlockCancelled(device: KeepTomorrowApi.DeviceCredentials) async throws {
        calls.append("cancel")
    }

    func leave(device: KeepTomorrowApi.DeviceCredentials) async throws {
        calls.append("leave")
    }

    func remove(device: KeepTomorrowApi.DeviceCredentials) async throws {
        calls.append("remove")
    }
}

final class AlertsSyncTests: XCTestCase {
    func testLightLevelNeverRegistersAndTrustedSyncWorksEndToEnd() async throws {
        let transport = FakeTransport()
        let now = Date(timeIntervalSince1970: 1_767_225_600)
        var server = AlertServerState()
        let contact = Contact(email: "sam@example.com", name: "Alex")
        let choice = AlertChoice(contact: contact, confirmsWanted: 1, removals: 0)

        // Light level never contacts the server.
        let light = LockState(locked: true, level: .light, mode: .trustedPerson)
        try await AlertsSync.sync(choice: choice, server: &server, lock: light, platform: .ios, transport: transport, now: now)
        let lightCalls = await transport.calls
        XCTAssertTrue(lightCalls.isEmpty)

        // Standard level registers, sets trusted person, checks in, and tracks confirmation.
        var std = LockState(locked: true, level: .standard, mode: .trustedPerson)
        try await AlertsSync.sync(choice: choice, server: &server, lock: std, platform: .ios, transport: transport, now: now)
        XCTAssertEqual(server.trusted, .waiting)

        await transport.setConfirmed(true)
        Unlock.request(state: &std, now: now)
        try await AlertsSync.sync(choice: choice, server: &server, lock: std, platform: .ios, transport: transport, now: now)
        XCTAssertEqual(server.trusted, .confirmed)

        let allCalls = await transport.calls
        XCTAssertEqual(allCalls, ["register:ios", "trusted:sam@example.com", "checkIn", "unlock:30", "checkIn"])
    }
}
