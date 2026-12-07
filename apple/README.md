# KeepTomorrow for iPhone, iPad and Mac

One Swift codebase targeting iOS 17+, iPadOS 17+ and macOS 14+.

## Structure

- `KeepTomorrowCore/`: Swift package with all shared logic and unit tests:
  - 3 free restriction levels (`Light`, `Standard`, `Strict`), instant upgrades, unlock-gated downgrades
  - Exact + wildcard domain blocklist engine (plain `.txt` + SHA-256 `.hashes`)
  - Minimal RFC 1035 DNS parser and NXDOMAIN responder
  - PIN PBKDF2-HMAC-SHA256 hashing with lockout backoff
  - 7-day / 14-day waiting period state machine
  - Trusted-person alert sync (`AlertsSync`) and anonymous site reporting (`KeepTomorrowApi`)
  - Signed daily blocklist updater (`ListUpdates`) with Ed25519 signature verification
  - Supervised iOS/iPadOS `.mobileconfig` generator (`SupervisedProfile`) for Strict mode
- `App/`: SwiftUI app shared across iPhone, iPad and Mac (level picker with Free feature matrix, setup wizard, home screen, trusted-person alert status, blocklist update check, unlock flow, Strict `.mobileconfig` export, and false-positive reporting).
- `DnsFilter/`: `NEPacketTunnelProvider` local DNS-only VPN extension (IPv4 + IPv6 UDP DNS, routes only DNS + popular public DNS resolvers, loads verified App Group list updates with bundled fallback).
- `MacDaemon/`: macOS Strict mode root helper (`KeepTomorrowDaemon`), PF DNS/DoH anchor generator, Chrome/Edge/Brave/Firefox managed DoH-off policies, account-lock recovery admin workflow, and offline hourly safety net (`safety-net.sh`). Distributed as a notarized `.pkg` outside the Mac App Store.
- `project.yml`: [XcodeGen](https://github.com/yonaskolb/XcodeGen) spec that generates `KeepTomorrow.xcodeproj`.

## Testing and building on macOS

```bash
cd apple/KeepTomorrowCore && swift test
cd ../MacDaemon && swift test
cd .. && xcodegen generate
open KeepTomorrow.xcodeproj
```

1. Select your Apple Developer Team on both `KeepTomorrow` and `DnsFilter` targets.
2. Bundle the current blocklists (`blocklist/`, `categories/`, `lists.version`) from `scripts/update-lists.sh` into `DnsFilter` resources.
3. Archive and upload for iOS, iPadOS and macOS via Xcode or Transporter.
4. For macOS Strict mode, build `apple/MacDaemon` in release mode, sign with `Developer ID Application` / `Developer ID Installer`, and notarize with `xcrun notarytool`.
