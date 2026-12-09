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

    func testCompilesAndMemoryMapsDirectoryIndexes() throws {
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("kt-idx-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: tmp) }
        let blockDir = tmp.appendingPathComponent("blocklist", isDirectory: true)
        let catDir = tmp.appendingPathComponent("categories", isDirectory: true)
        try FileManager.default.createDirectory(at: blockDir, withIntermediateDirectories: true)
        try FileManager.default.createDirectory(at: catDir, withIntermediateDirectories: true)

        try Data("# comment\nbet.example\nBET.EXAMPLE.\ncasino.test\n".utf8)
            .write(to: blockDir.appendingPathComponent("gambling.txt"))
        let extraHash = Data(SHA256.hash(data: Data("slots.example".utf8)))
        try extraHash.write(to: blockDir.appendingPathComponent("own-gambling.hashes"))
        let cryptoHash = Data(SHA256.hash(data: Data("coin.example".utf8)))
        try cryptoHash.write(to: catDir.appendingPathComponent("crypto.hashes"))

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

    func testRejectsInvalidIndexFiles() throws {
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("kt-bad-\(UUID().uuidString).ktidx")
        defer { try? FileManager.default.removeItem(at: tmp) }

        try Data("WRONGMAG".utf8).write(to: tmp)
        XCTAssertNil(Blocklist.openIndex(at: tmp))

        var truncated = Blocklist.indexMagic
        truncated.append(contentsOf: [1, 2, 3])
        try truncated.write(to: tmp)
        XCTAssertNil(Blocklist.openIndex(at: tmp))
    }
}
