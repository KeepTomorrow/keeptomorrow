# KeepTomorrow for iPhone, iPad and Mac

Universal SwiftUI app and local DNS Network Extension (`NEPacketTunnelProvider`) sharing the same three restriction levels (**Light**, **Standard**, **Strict**) and blocklist format as Android and Windows.

## Layout

- `KeepTomorrowCore/`: Swift Package with the shared blocklist matcher, RFC 1035 DNS parser/NXDOMAIN builder, PBKDF2 PIN hashing, waiting-period/upgrade/downgrade unlock rules, and backend client (`platform: "ios"` or `"macos"`).
- `App/`: Universal SwiftUI interface for iPhone, iPad and Mac, including the 3-level picker and plan comparison view.
- `DnsFilter/`: `NEPacketTunnelProvider` local DNS VPN extension.
- `project.yml`: XcodeGen specification to generate `KeepTomorrow.xcodeproj` on macOS.

## Build and test on macOS

1. Run `scripts/update-lists.sh` from the repository root so the blocklists exist.
2. Run core unit tests:
   ```bash
   cd apple/KeepTomorrowCore
   swift test
   ```
3. Generate and open the Xcode project (requires Xcode 16+ and [XcodeGen](https://github.com/yonaskolb/XcodeGen)):
   ```bash
   cd apple
   xcodegen generate
   open KeepTomorrow.xcodeproj
   ```
4. Select your Apple Developer signing team and enable the **App Groups** (`group.app.keeptomorrow`) and **Network Extensions** (`packet-tunnel-provider`) capabilities.

## Restriction levels on Apple platforms

- **Light (App Store):** Local DNS filter (`NEPacketTunnelProvider`). Turn off or uninstall anytime.
- **Standard (App Store):** Local DNS filter with a 7-day wait or trusted-person PIN and optional email alerts. On iOS/iPadOS, FamilyControls (`ManagedSettings`) can be added once Apple approves the entitlement.
- **Strict:**
  - **macOS:** System `LaunchDaemon` + standard user account lock (same architecture as Windows Strict).
  - **iOS / iPadOS:** Supervised `.mobileconfig` profile (installed via Apple Configurator) enforcing Always-On DNS/VPN and blocking app deletion.
