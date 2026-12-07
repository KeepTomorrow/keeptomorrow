import CryptoKit
import Foundation
import XCTest
@testable import KeepTomorrowCore

final class ListUpdatesTests: XCTestCase {
    func testVerifiesSignatureAndParsesManifest() throws {
        let key = Curve25519.Signing.PrivateKey()
        let pubHex = key.publicKey.rawRepresentation.map { String(format: "%02x", $0) }.joined()
        let listData = Data("example.org\n".utf8)
        let hash = ListUpdates.sha256Hex(listData)
        let manifestText = """
        keeptomorrow-lists 1
        version 202612070000
        \(hash) \(listData.count) blocklist/hagezi-gambling.txt
        """
        let manifestData = Data(manifestText.utf8)
        let sig = try key.signature(for: manifestData)

        XCTAssertTrue(ListUpdates.verify(message: manifestData, signature: sig, publicKeyHex: pubHex))
        XCTAssertFalse(ListUpdates.verify(message: Data("tampered".utf8), signature: sig, publicKeyHex: pubHex))

        let parsed = ListUpdates.parse(manifestData)
        XCTAssertEqual(parsed?.version, 202612070000)
        XCTAssertEqual(parsed?.entries.count, 1)
        XCTAssertEqual(parsed?.entries.first?.path, "blocklist/hagezi-gambling.txt")

        // Rejects path traversal
        let bad = Data("keeptomorrow-lists 1\nversion 1\n\(hash) 10 ../evil.txt\n".utf8)
        XCTAssertNil(ListUpdates.parse(bad))

        // Verifies installed directory integrity
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("kt-lists-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: tmp) }
        try FileManager.default.createDirectory(at: tmp.appendingPathComponent("blocklist"), withIntermediateDirectories: true)
        try listData.write(to: tmp.appendingPathComponent("blocklist/hagezi-gambling.txt"))
        try sig.write(to: tmp.appendingPathComponent("manifest.sig"))
        try manifestData.write(to: tmp.appendingPathComponent("manifest"))
        XCTAssertEqual(ListUpdates.installed(in: tmp, publicKeyHex: pubHex)?.version, 202612070000)

        // Tampering invalidates installed set
        try Data("changed".utf8).write(to: tmp.appendingPathComponent("blocklist/hagezi-gambling.txt"))
        XCTAssertNil(ListUpdates.installed(in: tmp, publicKeyHex: pubHex))
    }

    func testSupervisedProfileContainsVpnAndAppRemovalRestrictions() {
        let xml = SupervisedProfile.generate()
        XCTAssertTrue(xml.contains("com.apple.vpn.managed"))
        XCTAssertTrue(xml.contains("app.keeptomorrow.dnsfilter"))
        XCTAssertTrue(xml.contains("<key>allowAppRemoval</key>"))
        XCTAssertTrue(xml.contains("<key>PayloadRemovalDisallowed</key>"))
    }
}
