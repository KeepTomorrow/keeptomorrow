import XCTest
@testable import KeepTomorrowCore

final class ContactTests: XCTestCase {
    func testParsesValidContactsAndRejectsInvalidOnes() {
        let valid = Contact.make(email: " Sam@Example.COM ", name: "Alex")
        XCTAssertEqual(valid, Contact(email: "sam@example.com", name: "Alex"))
        XCTAssertNil(Contact.make(email: "not-an-email", name: "Alex"))
        XCTAssertNil(Contact.make(email: "sam@example.com", name: "Alex<script>"))
    }

    func testExtractsDomainFromLinksAndPlainHosts() {
        XCTAssertEqual(Reports.domain(from: "https://Sub.Example.com/path?x=1"), "sub.example.com")
        XCTAssertEqual(Reports.domain(from: "example.com"), "example.com")
        XCTAssertNil(Reports.domain(from: "localhost"))
        XCTAssertNil(Reports.domain(from: "not a domain"))
    }
}
