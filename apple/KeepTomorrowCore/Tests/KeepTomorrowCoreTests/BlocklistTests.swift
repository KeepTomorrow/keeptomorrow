import Foundation
import XCTest
@testable import KeepTomorrowCore

final class BlocklistTests: XCTestCase {
    private func hashBlob(_ domains: [String]) -> Data {
        var out = Data(capacity: domains.count * 8)
        for domain in domains {
            var be = Blocklist.hash64(forNormalizedDomain: domain).bigEndian
            withUnsafeBytes(of: &be) { out.append(contentsOf: $0) }
        }
        return out
    }

    func testFnv1aMatchesCrossPlatformVector() {
        XCTAssertEqual(Blocklist.hash64(forNormalizedDomain: "example.org"), 0xEE7160631269BF51)
    }

    func testBlocksExactAndSubdomainsOnly() {
        let list = Blocklist.parsePlain([
            "# comment\n! adblock comment\n0.0.0.0 hosts.example # inline\n||adblock.example^\n*.wild.example\nexample.org\n",
        ])
        XCTAssertTrue(list.isBlocked("example.org"))
        XCTAssertTrue(list.isBlocked("sub.example.org"))
        XCTAssertTrue(list.isBlocked("SUB.EXAMPLE.ORG."))
        XCTAssertTrue(list.isBlocked("www.hosts.example"))
        XCTAssertTrue(list.isBlocked("adblock.example"))
        XCTAssertTrue(list.isBlocked("sub.wild.example"))
        XCTAssertFalse(list.isBlocked("notexample.org"))
        XCTAssertFalse(list.isBlocked("example.com"))
    }

    func testBlocksHashedEntriesAndSubdomains() {
        let list = Blocklist.parseHashes([hashBlob(["example.net", "second.example"])])
        XCTAssertTrue(list.isBlocked("example.net"))
        XCTAssertTrue(list.isBlocked("a.b.example.net"))
        XCTAssertTrue(list.isBlocked("second.example"))
        XCTAssertFalse(list.isBlocked("example.com"))
    }

    func testCompilesAndMemoryMapsDirectoryIndexes() throws {
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("kt-idx-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: tmp) }
        let blockDir = tmp.appendingPathComponent("blocklist", isDirectory: true)
        let catDir = tmp.appendingPathComponent("categories", isDirectory: true)
        try FileManager.default.createDirectory(at: blockDir, withIntermediateDirectories: true)
        try FileManager.default.createDirectory(at: catDir, withIntermediateDirectories: true)

        try Data("# comment\nbet.example\nBET.EXAMPLE.\n0.0.0.0 casino.test\n".utf8)
            .write(to: blockDir.appendingPathComponent("gambling.txt"))
        try hashBlob(["slots.example"]).write(to: blockDir.appendingPathComponent("own-gambling.hashes"))
        try hashBlob(["coin.example"]).write(to: catDir.appendingPathComponent("crypto.hashes"))

        try Blocklist.compileDirectory(tmp)

        let coreIdx = blockDir.appendingPathComponent(Blocklist.coreIndexFileName)
        let cryptoIdx = catDir.appendingPathComponent(Blocklist.categoryIndexFileName(for: .crypto))
        XCTAssertTrue(FileManager.default.fileExists(atPath: coreIdx.path))
        XCTAssertTrue(FileManager.default.fileExists(atPath: cryptoIdx.path))
        XCTAssertEqual(Blocklist.availableCategories(in: tmp), [.crypto])

        // Remove raw files to verify loadDirectory uses the compiled memory-mapped .ktidx files.
        try FileManager.default.removeItem(at: blockDir.appendingPathComponent("gambling.txt"))
        try FileManager.default.removeItem(at: blockDir.appendingPathComponent("own-gambling.hashes"))
        try FileManager.default.removeItem(at: catDir.appendingPathComponent("crypto.hashes"))

        let coreOnly = Blocklist.loadDirectory(tmp, categories: [])
        XCTAssertEqual(coreOnly.count, 3)
        XCTAssertTrue(coreOnly.isBlocked("bet.example"))
        XCTAssertTrue(coreOnly.isBlocked("www.casino.test"))
        XCTAssertTrue(coreOnly.isBlocked("app.slots.example"))
        XCTAssertFalse(coreOnly.isBlocked("coin.example"))

        let withCrypto = Blocklist.loadDirectory(tmp, categories: [.crypto])
        XCTAssertEqual(withCrypto.count, 4)
        XCTAssertTrue(withCrypto.isBlocked("trade.coin.example"))
        XCTAssertFalse(withCrypto.isBlocked("safe.example"))
    }

    func testRejectsInvalidAndLegacyIndexFiles() throws {
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("kt-bad-\(UUID().uuidString).ktidx")
        defer { try? FileManager.default.removeItem(at: tmp) }

        try Data("WRONGMAG".utf8).write(to: tmp)
        XCTAssertNil(Blocklist.openIndex(at: tmp))

        // Older SHA-256 KTIDX01 indexes must be rejected rather than silently failing to match.
        var legacy = Data("KTIDX01\0".utf8)
        legacy.append(Data(repeating: 0, count: 8))
        try legacy.write(to: tmp)
        XCTAssertNil(Blocklist.openIndex(at: tmp))

        var truncated = Blocklist.indexMagic
        truncated.append(contentsOf: [1, 2, 3])
        try truncated.write(to: tmp)
        XCTAssertNil(Blocklist.openIndex(at: tmp))
    }
}
