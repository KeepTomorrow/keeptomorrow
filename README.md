# KeepTomorrow

A gambling self-exclusion tool that's hard to switch off on impulse. Once it's locked, only a
trusted person's PIN or a waiting period unlocks it.

The Android beta is available at https://keeptomorrow.app. On Android 11 or newer you can
set it up entirely on the phone. The Windows blocker and Android setup helper are in testing.

## How it works

- A DNS filter runs on the device and answers blocked names as if they didn't exist. It decides on
  the device, and nothing about your browsing is sent to us.
- On Android the app becomes device owner, so it can block uninstalling, safe mode, factory reset
  from Settings and changes to the VPN or Private DNS. On-phone setup pairs with Android's
  wireless debugging using [Kadb](https://github.com/Flyfish233/Kadb). The Windows helper
  guides you through the same setup over Wi-Fi or, on Android 10 and newer, a USB data cable.
- On Windows a service runs the filter, and the user's account becomes a standard account while
  it's locked.
- The waiting period is 7 days. With a trusted person, a 30-day wait is the fallback if they can't
  be reached.
- The server sends the optional emails to the trusted person, takes reports of wrongly blocked
  sites (only the domain) and serves list and app updates. See the
  [privacy policy](https://keeptomorrow.app/privacy).

## Layout

- `android/`: the Android app (Kotlin, Jetpack Compose) and its TCP DNS endpoint (Rust)
- `windows/`: the Windows service, app and Android setup helper (C#, .NET 10)
- `server/`: the backend, a Cloudflare Worker (TypeScript). Its [README](server/README.md) has the API.
- `website/`: keeptomorrow.app, served by the same Worker
- `scripts/`: list downloads, publishing and tests

## Building

Both apps build from blocklists that aren't in the repo. Download them first (needs bash, curl and
Python 3.10 or newer):

    bash scripts/update-lists.sh

- Android (JDK 17, Android SDK, NDK 28.2.13676358, Rust and cargo-ndk): install the
  native build tools once with `cargo install cargo-ndk --version 4.1.2 --locked` and
  `rustup target add aarch64-linux-android armv7-linux-androideabi i686-linux-android x86_64-linux-android`.
  Build with `cd android && ./gradlew :app:assembleDebug`. Debug builds also
  block example.org, to test the filter without visiting gambling sites.
- Windows (.NET 10 SDK): `dotnet build windows/KeepTomorrow.slnx`. The service changes DNS and
  firewall settings, so try it in Windows Sandbox (`windows/sandbox/run.ps1`), not on your own PC.
- Server (Node.js 24): `cd server && npm install && npm test`.

## Blocklists

Gambling sites come from [HaGeZi's DNS blocklists](https://github.com/hagezi/dns-blocklists)
(GPL-3.0) and from government blocklists of illegal gambling sites (Poland's Ministry of Finance,
Italy's ADM, Switzerland's Gespa, Romania's ONJN through
[a mirror](https://github.com/null-p4n/onjn-adblock-list), and Greece's HGC). Our own list and the
optional categories (crypto, trading, skins) are private: our builds ship them only as hashes, and
builds from this repo leave them out.

## Licence

GPL-3.0, see [LICENSE](LICENSE). Contact: hello@keeptomorrow.app. To report a security issue, see
[SECURITY.md](SECURITY.md).
