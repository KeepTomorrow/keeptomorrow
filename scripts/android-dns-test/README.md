# Android DNS acceptance test

Run this in Linux or WSL with the Android SDK, KVM and unprivileged user namespaces available. Install the system image before starting. In WSL, keep the evidence directory on the Linux filesystem for faster cold boots. Use the published beta.2 APK (version code 3) and a beta.3 candidate (version code 4) signed with the same Android release certificate.

```bash
tests="$PWD/scripts/android-dns-test"
evidence=$(mktemp -d)
bash "$tests/build-probe.sh" "$evidence/probe.apk"
bash "$tests/emulator.sh" 'system-images;android-36;google_apis;x86_64' \
  keeptomorrow-dns-test 5076 5630 "$evidence" -- bash "$tests/acceptance.sh" \
  /absolute/path/to/KeepTomorrow-3.apk /absolute/path/to/KeepTomorrow-4.apk "$evidence/probe.apk"
```

The emulator has its own ADB server and a loopback-only network. The test installs v3, upgrades it to v4, and uses the app's normal setup to activate protection. Before enrollment it waits for the stock launcher and checks for zero accounts. If System UI stalls during cold boot, the fixture selects its standard Wait action once. A separate test app starts before the lock and reports the result over the emulator's local network.

The probe checks IPv4 and IPv6, allowed and blocked DNS answers, a truncated UDP answer retried over TCP, split frames, and multiple queries in one write. The local resolver's TCP TXT answer is 2,048 bytes. The Firefox DNS canary must return NXDOMAIN inside the VPN and never appear in the upstream log. The evidence directory holds the probe result and resolver log.
