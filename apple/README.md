# KeepTomorrow for iPhone, iPad and Mac

One Swift codebase targeting iOS 17+, iPadOS 17+ and macOS 14+.

## Structure

- `KeepTomorrowCore/`: Swift package with all shared logic and unit tests:
  - 3 free restriction levels (`Light`, `Standard`, `Strict`), instant upgrades, unlock-gated downgrades
  - Compact memory-mapped `.ktidx` blocklist engine (sorted 64-bit SHA-256 prefixes, ~6 MB for 770k domains, near-zero dirty RAM for the 50 MB iOS Network Extension limit) plus plain `.txt` and `.hashes` loaders
  - Minimal RFC 1035 DNS parser and NXDOMAIN responder
  - PIN PBKDF2-HMAC-SHA256 hashing with lockout backoff
  - 7-day / 14-day waiting period state machine
  - Trusted-person alert sync (`AlertsSync`) and anonymous site reporting (`KeepTomorrowApi`)
  - Signed daily blocklist updater (`ListUpdates`) with streaming SHA-256 verification and automatic `.ktidx` compilation
  - Supervised iOS/iPadOS `.mobileconfig` generator (`SupervisedProfile`) for Strict mode
- `App/`: SwiftUI app shared across iPhone, iPad and Mac (level picker with Free feature matrix, setup wizard, home screen with live VPN status, trusted-person alert status, blocklist update check, unlock flow, Strict `.mobileconfig` export, and false-positive reporting).
- `DnsFilter/`: `NEPacketTunnelProvider` local DNS-only VPN extension (IPv4 + IPv6 UDP DNS, routes only DNS + popular public DNS resolvers, memory-mapped `.ktidx` lookup, 3-second query timeout, IPv4/IPv6 resolver failover, concurrency cap, and live hot-reload via `handleAppMessage`).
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
2. Compile the current blocklists into compact `.ktidx` indexes: `bash scripts/update-lists.sh && python3 -I scripts/build-apple-index.py android/app/src/main/assets apple/DnsFilter/BundledLists`.
3. Archive and upload for iOS, iPadOS and macOS via Xcode, Xcode Cloud (`apple/ci_scripts/ci_post_clone.sh`), or Transporter.
4. For macOS Strict mode, build `apple/MacDaemon` in release mode, sign with `Developer ID Application` / `Developer ID Installer`, and notarize with `xcrun notarytool`.
