import Foundation
import XCTest
@testable import KeepTomorrowCore

final class SupervisedProfileTests: XCTestCase {
    func testProfileIsValidPropertyListWithStrictRestrictions() throws {
        let xml = SupervisedProfile.generate()
        let data = try XCTUnwrap(xml.data(using: .utf8))
        let plist = try PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any]
        let root = try XCTUnwrap(plist)

        XCTAssertEqual(root["PayloadRemovalDisallowed"] as? Bool, true)
        XCTAssertEqual(root["PayloadIdentifier"] as? String, "app.keeptomorrow.profile.strict")

        let contents = try XCTUnwrap(root["PayloadContent"] as? [[String: Any]])
        XCTAssertEqual(contents.count, 2)

        let vpn = contents[0]
        XCTAssertEqual(vpn["PayloadType"] as? String, "com.apple.vpn.managed")
        let vpnDict = try XCTUnwrap(vpn["VPN"] as? [String: Any])
        XCTAssertEqual(vpnDict["ProviderBundleIdentifier"] as? String, "app.keeptomorrow.dnsfilter")
        XCTAssertEqual(vpnDict["OnDemandEnabled"] as? Int, 1)

        let restrictions = contents[1]
        XCTAssertEqual(restrictions["PayloadType"] as? String, "com.apple.applicationaccess")
        XCTAssertEqual(restrictions["allowAppRemoval"] as? Bool, false)
        XCTAssertEqual(restrictions["allowEraseContentAndSettings"] as? Bool, false)
        XCTAssertEqual(restrictions["allowVPNCreation"] as? Bool, false)
    }
}
