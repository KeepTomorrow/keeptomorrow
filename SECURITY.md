# Security Policy

## Reporting a vulnerability or lock bypass

Please report security vulnerabilities and ways around the lock or DNS filter privately by emailing **hello@keeptomorrow.app**. Do not open a public GitHub issue or pull request for an unpatched vulnerability or bypass.

### What to include

- Affected platform and edition (Android Play, Android direct APK, Windows, Apple iOS/macOS, or server)
- App version and restriction level (Light, Standard, or Strict)
- Clear steps to reproduce the issue on your own device

We aim to acknowledge private reports within 7 days and work with you on a fix before any public disclosure.

## Scope

In scope:

- The Android apps (`full` and `play` editions)
- The Windows blocker, installer, and Phone Setup helper
- The Apple apps (iOS, iPadOS, macOS) and macOS Strict daemon
- The server and website at `keeptomorrow.app`
- Signed update verification for blocklists and installers

## Testing rules

- Test only on your own devices, never on anyone else's.
- Do not open real gambling sites to test filtering. Debug builds block `example.org` (DNS) and `org.example.listedapp` (Android app guard/pause).
- Do not run automated denial-of-service or spam tests against `keeptomorrow.app`.
