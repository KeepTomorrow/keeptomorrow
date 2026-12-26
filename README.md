# KeepTomorrow

[![CI](https://github.com/KeepTomorrow/keeptomorrow/actions/workflows/ci.yml/badge.svg)](https://github.com/KeepTomorrow/keeptomorrow/actions/workflows/ci.yml)
[![CodeQL](https://github.com/KeepTomorrow/keeptomorrow/actions/workflows/codeql.yml/badge.svg)](https://github.com/KeepTomorrow/keeptomorrow/actions/workflows/codeql.yml)
[![Apple Build and Tests](https://github.com/KeepTomorrow/keeptomorrow/actions/workflows/apple.yml/badge.svg)](https://github.com/KeepTomorrow/keeptomorrow/actions/workflows/apple.yml)
[![OpenSSF Best Practices](https://www.bestpractices.dev/projects/18708/badge)](https://www.bestpractices.dev/projects/18708)
[![Translation status](https://hosted.weblate.org/widget/keeptomorrow/svg-badge.svg)](https://hosted.weblate.org/engage/keeptomorrow/)

A free, open-source gambling blocker where you choose how strict the lock is: **Light**, **Standard**, or **Strict**. Every level is free.

Downloads, running costs, setup guides, and our [overview for therapists and institutions](https://keeptomorrow.app/for-therapists) live at https://keeptomorrow.app.

## How it works

- **Local DNS filter:** checks over 700,000 gambling domains on the device and answers blocked names with NXDOMAIN. Nothing about your browsing is sent to our server. On Android, calling services and curated banking, payment and eID apps stay outside the local VPN for everyday reliability.
- **Gambling app blocking (Android):** Strict pauses listed gambling apps via device owner; the Google Play edition offers an opt-in Accessibility app guard.
- **Three free restriction levels:**
  - **Light:** local DNS filter you can switch off or uninstall anytime.
  - **Standard:** adds a 7-day wait or a trusted person's PIN (with optional email alerts and a 30-day fallback) while keeping quick setup and normal user rights.
  - **Strict:** full device lock (Android device-owner mode, Windows standard user account, iOS/iPadOS supervised `.mobileconfig`, or macOS Strict daemon) so it cannot be stopped on impulse.
  - Upgrading to a stricter level is instant; downgrading from Standard or Strict requires completing your unlock.
- **Server:** sends optional trusted-person emails, accepts anonymous domain-only false-positive reports, serves signed blocklist and app updates, and hosts keeptomorrow.app. See the [privacy policy](https://keeptomorrow.app/privacy).

## Layout

- `android/`: Android app (Kotlin, Jetpack Compose; `full` direct APK and `play` Google Play flavors) and TCP DNS endpoint (Rust)
- `windows/`: Windows service, app, and Android Strict setup helper (C#, .NET 10)
- `apple/`: iPhone, iPad, and Mac app (Swift, SwiftUI, `NEPacketTunnelProvider`) plus macOS Strict daemon (`apple/MacDaemon/`)
- `server/`: Cloudflare Worker backend (TypeScript, D1, R2). See [server/README.md](server/README.md).
- `website/`: keeptomorrow.app static site, served by the same Worker
- `scripts/`: blocklist downloads, signed publishing, and site checks

## Building

Download the public blocklists first (requires bash, curl, and Python 3.10+):

    bash scripts/update-lists.sh

- **Android** (JDK 17+, Android SDK, NDK 28.2.13676358, Rust, `cargo-ndk 4.1.2`):
  `cd android && ./gradlew :app:assembleFullDebug :app:testFullDebugUnitTest :app:testPlayDebugUnitTest`
  Debug builds also block `example.org` (DNS) and `org.example.listedapp` (app guard/pause) so you can test blocking without visiting gambling sites or installing gambling apps.
- **Windows** (.NET 10 SDK):
  `dotnet test windows/KeepTomorrow.slnx`
  The service modifies DNS and firewall settings; test installs in Windows Sandbox (`windows/sandbox/run.ps1`), not on your host PC.
- **Apple** (macOS 14+ with Xcode 16+ and XcodeGen):
  `cd apple/KeepTomorrowCore && swift test && cd ../MacDaemon && swift test && cd .. && xcodegen generate`
- **Server** (Node.js 24):
  `cd server && npm install && npm test`
- **Website check**:
  `python3 scripts/check-site.py`

## Blocklists

Gambling domains come from [HaGeZi's DNS blocklists](https://github.com/hagezi/dns-blocklists) (GPL-3.0) and national regulator lists (Poland MF, Italy ADM, Switzerland Gespa, Romania ONJN via [mirror](https://github.com/null-p4n/onjn-adblock-list), and Greece HGC). Our curated additions, gambling app package list and optional categories (crypto, trading, skins) ship as hashes in official releases and are omitted from public source builds.

## Contributing

Code reviews, bug reports, accessibility improvements, and native-speaker translations are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md) and our [Code of Conduct](CODE_OF_CONDUCT.md) before opening a pull request.

Please report security vulnerabilities or ways around the lock or filter privately using [SECURITY.md](SECURITY.md), never in a public issue.

## Licence

GPL-3.0, see [LICENSE](LICENSE). Contact: hello@keeptomorrow.app. Security disclosures: [SECURITY.md](SECURITY.md).
