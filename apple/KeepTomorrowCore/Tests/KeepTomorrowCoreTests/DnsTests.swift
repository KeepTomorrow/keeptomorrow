import Foundation
import XCTest
@testable import KeepTomorrowCore

final class DnsTests: XCTestCase {
    func testParsesQueryAndBuildsNxdomain() {
        // Minimal A query for example.org (id = 0x1234)
        var query = Data([
            0x12, 0x34, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            7, 0x65, 0x78, 0x61, 0x6d, 0x70, 0x6c, 0x65,
            3, 0x6f, 0x72, 0x67,
            0x00,
            0x00, 0x01, 0x00, 0x01,
        ])
        XCTAssertEqual(Dns.queryName(from: query), "example.org")

        let reply = Dns.nxdomain(for: query)
        XCTAssertNotNil(reply)
        XCTAssertEqual(reply?[0], 0x12)
        XCTAssertEqual(reply?[1], 0x34)
        XCTAssertEqual((reply?[2] ?? 0) & 0x80, 0x80) // QR=1
        XCTAssertEqual((reply?[3] ?? 0) & 0x0F, 3)    // NXDOMAIN

        query[2] = 0x81 // Response, not a query
        XCTAssertNil(Dns.queryName(from: query))
    }
}
