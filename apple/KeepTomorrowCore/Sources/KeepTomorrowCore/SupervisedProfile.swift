import Foundation

/// Generates a supervised Apple `.mobileconfig` profile for Strict mode on iPhone and iPad.
/// Installed on a supervised device via Apple Configurator, it enforces On-Demand KeepTomorrow DNS
/// and blocks deleting the app or removing the profile without unlocking.
public enum SupervisedProfile {
    public static func generate(
        profileUUID: UUID = UUID(),
        vpnPayloadUUID: UUID = UUID(),
        restrictionsUUID: UUID = UUID()
    ) -> String {
        """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>PayloadContent</key>
          <array>
            <dict>
              <key>PayloadType</key>
              <string>com.apple.vpn.managed</string>
              <key>PayloadVersion</key>
              <integer>1</integer>
              <key>PayloadIdentifier</key>
              <string>app.keeptomorrow.profile.vpn</string>
              <key>PayloadUUID</key>
              <string>\(vpnPayloadUUID.uuidString)</string>
              <key>PayloadDisplayName</key>
              <string>KeepTomorrow Local DNS</string>
              <key>UserDefinedName</key>
              <string>KeepTomorrow</string>
              <key>VPNType</key>
              <string>VPN</string>
              <key>VPNSubType</key>
              <string>app.keeptomorrow</string>
              <key>VPN</key>
              <dict>
                <key>ProviderBundleIdentifier</key>
                <string>app.keeptomorrow.dnsfilter</string>
                <key>RemoteAddress</key>
                <string>KeepTomorrow Local DNS</string>
                <key>OnDemandEnabled</key>
                <integer>1</integer>
                <key>OnDemandRules</key>
                <array>
                  <dict>
                    <key>Action</key>
                    <string>Connect</string>
                  </dict>
                </array>
              </dict>
            </dict>
            <dict>
              <key>PayloadType</key>
              <string>com.apple.applicationaccess</string>
              <key>PayloadVersion</key>
              <integer>1</integer>
              <key>PayloadIdentifier</key>
              <string>app.keeptomorrow.profile.restrictions</string>
              <key>PayloadUUID</key>
              <string>\(restrictionsUUID.uuidString)</string>
              <key>PayloadDisplayName</key>
              <string>KeepTomorrow App Protection</string>
              <key>allowAppRemoval</key>
              <false/>
              <key>allowEraseContentAndSettings</key>
              <false/>
              <key>allowVPNCreation</key>
              <false/>
            </dict>
          </array>
          <key>PayloadDisplayName</key>
          <string>KeepTomorrow Strict Lock</string>
          <key>PayloadDescription</key>
          <string>Keeps KeepTomorrow's local gambling DNS filter always on and blocks impulsive removal on supervised devices.</string>
          <key>PayloadIdentifier</key>
          <string>app.keeptomorrow.profile.strict</string>
          <key>PayloadOrganization</key>
          <string>KeepTomorrow</string>
          <key>PayloadRemovalDisallowed</key>
          <true/>
          <key>PayloadType</key>
          <string>Configuration</string>
          <key>PayloadUUID</key>
          <string>\(profileUUID.uuidString)</string>
          <key>PayloadVersion</key>
          <integer>1</integer>
        </dict>
        </plist>
        """
    }
}
