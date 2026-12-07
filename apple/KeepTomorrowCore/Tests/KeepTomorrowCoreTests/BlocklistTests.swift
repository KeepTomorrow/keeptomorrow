import CryptoKit
import Foundation
import XCTest
@testable import KeepTomorrowCore

final class BlocklistTests: XCTestCase {
    func testBlocksExactAndSubdomainsOnly() {
        let list = Blocklist.parsePlain(["# comment\n", "example.org\n"])
        XCTAssertTrue(list.isBlocked("example.org"))
        XCTAssertTrue(list.isBlocked("sub.example.org"))
        XCTAssertTrue(list.isBlocked("SUB.EXAMPLE.ORG."))
        XCTAssertFalse(list.isBlocked("notexample.org"))
        XCTAssertFalse(list.isBlocked("example.com"))
    }

    func testBlocksHashedEntriesAndSubdomains() {
        let digest = Data(SHA256.hash(data: Data("example.net".utf8)))
        let list = Blocklist.parseHashes([digest])
        XCTAssertTrue(list.isBlocked("example.net"))
        XCTAssertTrue(list.isBlocked("a.b.example.net"))
        XCTAssertFalse(list.isBlocked("example.com"))
    }
}
