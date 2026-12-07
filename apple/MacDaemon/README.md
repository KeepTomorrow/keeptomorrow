# KeepTomorrow macOS Strict Daemon

Root helper package for **Strict** mode on macOS, distributed as a signed and notarized `.pkg` outside the Mac App Store (Apple's Mac App Store sandbox does not allow LaunchDaemons, PF firewall anchors, or account-role changes).

## What Strict mode enforces on macOS

1. **Account lock**: creates a recovery admin account (`KeepTomorrowAdmin`) with a random 20-character recovery code, verifies it is in the `admin` group, and only then removes your regular account from `admin`.
2. **PF firewall anchor** (`/etc/pf.anchors/app.keeptomorrow`): blocks direct outbound UDP/TCP port 53, DoT port 853, and public DoH endpoints for non-root users while keeping loopback and root DNS resolution working.
3. **Browser DoH policies** (`/Library/Managed Preferences/*.plist`): turns off DNS-over-HTTPS in Chrome, Edge, Brave, and Firefox so browser queries use the system resolver.
4. **Offline safety net** (`LaunchDaemons/safety-net.sh` + `app.keeptomorrow.safetynet.plist`): runs hourly as root and automatically restores admin rights and removes PF rules if the daemon stops beating for longer than your waiting period (7 days or 14 days).

## Build and test

```bash
cd apple/MacDaemon
swift test
swift build -c release
```

## Packaging for release

Sign the binary with a `Developer ID Application` certificate, package it with `pkgbuild` / `productbuild` signed with `Developer ID Installer`, and notarize with `xcrun notarytool submit`.
