# Contributing to KeepTomorrow

Thank you for helping make KeepTomorrow safer, clearer, and more reliable. Every contribution matters, whether it is code, a bug report, a security audit, documentation, or a translation.

## Ways to help

- **Code and tests:** bug fixes, platform improvements, and test coverage across Android, Windows, Apple, the Cloudflare Worker server, and the website.
- **Security and bypass reviews:** testing the DNS filter, app guard, and Strict locks on your own devices. Report bypasses and vulnerabilities privately as described in [SECURITY.md](SECURITY.md), never in a public issue.
- **Translations:** native-speaker translations and reviews for the website and apps across our 16 languages (and new languages). The easiest way is in your browser on [Hosted Weblate](https://hosted.weblate.org/engage/keeptomorrow/), or via pull request using the steps below.
- **Documentation and accessibility:** clearer setup steps, screen-reader fixes, and better error messages.
- **Missed or wrongly blocked sites:** use the Feedback button on [keeptomorrow.app](https://keeptomorrow.app) or the app's report button instead of opening a public GitHub issue, so you do not expose browsing details publicly.

## Safety rules

1. **Never visit gambling sites to test.** Debug builds block `example.org` (DNS) and `org.example.listedapp` (Android app guard/pause) so you can verify blocking safely.
2. **Test Windows installs in Windows Sandbox, not on your host PC.** The Windows service modifies DNS, firewall, browser policies, and user accounts in Strict mode. Use `windows/sandbox/run.ps1`.
3. **Report lock bypasses and vulnerabilities privately.** Follow [SECURITY.md](SECURITY.md) rather than posting exploits in issues or pull requests.

## Setting up locally

Download the public blocklists first (requires bash, `curl`, and Python 3.10+):

```bash
bash scripts/update-lists.sh
```

Our curated private additions (`lists/private/`) are excluded from the public repository so gambling operators cannot trivially inspect our extra hashes. Every public build and test suite passes without them.

### Running checks by component

- **Android + Rust TCP DNS** (JDK 17+, Android SDK, NDK `28.2.13676358`, Rust, `cargo-ndk 4.1.2`):
  ```bash
  cd android/tcp-dns && cargo test --locked
  cd .. && ./gradlew :app:testFullDebugUnitTest :app:testPlayDebugUnitTest
  ```
- **Windows** (.NET 10 SDK):
  ```bash
  dotnet test windows/KeepTomorrow.slnx
  ```
- **Apple** (macOS 14+, Xcode 16+, XcodeGen):
  ```bash
  cd apple/KeepTomorrowCore && swift test
  cd ../MacDaemon && swift test
  cd .. && xcodegen generate
  ```
- **Server** (Node.js 24, or Node 22.12+ with npm 11):
  ```bash
  cd server && npm ci && npm run check && npm test
  ```
- **Website checks** (Python 3.10+):
  ```bash
  python3 scripts/build-site.py --check
  python3 scripts/check-site.py
  ```

## Adding or improving a website translation

The English pages in `website/*.html` are the source of truth, and localized static pages (`/de/`, `/da/`, `/ru/`, etc.) are built from JSON catalogs in `website/i18n/`.

1. Copy `website/i18n/en.json` to `website/i18n/<lang>.json` (using a lowercase BCP 47 code such as `ro`, `hu`, `el`, or `ja`).
2. Translate every value in `"ui"` and `"strings"`. Keep HTML tags (`<a>`, `<strong>`, `<code>`, `<span class="nowrap">`) and `{placeholder}` variables intact, and do not add language prefixes to `href="/..."` links (`build-site.py` rewrites internal links automatically).
3. Add a lightweight 24x16 SVG flag in `website/flags/` and add the language entry (including its flag, search terms, and localized forbidden medical-claim regex) to `website/i18n/locales.json`.
4. Generate and verify all pages:
   ```bash
   python3 scripts/build-site.py
   python3 scripts/check-site.py
   ```

## Adding or improving an Android translation

1. Copy `android/app/src/main/res/values/strings.xml` to `android/app/src/main/res/values-<lang>/strings.xml` and `android/app/src/play/res/values/strings.xml` to `android/app/src/play/res/values-<lang>/strings.xml`.
2. Add `<locale android:name="<lang>" />` to `android/app/src/main/res/xml/locales_config.xml` and add the language + flag to `android/app/src/main/kotlin/app/keeptomorrow/ui/LanguagePicker.kt`.
3. Add `<lang>` to `StringsResourceTest.kt` and run `./gradlew :app:testFullDebugUnitTest :app:testPlayDebugUnitTest` to verify matching keys, placeholders, plural forms, and wording rules.

## Adding or improving a Windows translation

Both Windows apps embed UTF-8 JSON catalogs (`windows/App/i18n/` and `windows/PhoneSetup/i18n/`) directly in their assemblies so signed builds never emit unsigned satellite DLLs.

1. Copy `windows/App/i18n/en.json` to `windows/App/i18n/<lang>.json` and `windows/PhoneSetup/i18n/en.json` to `windows/PhoneSetup/i18n/<lang>.json`.
2. Translate every value, keeping `{0}`, `{1}` placeholders intact and adding the CLDR plural suffixes required for your language (`_one`/`_other`, or `_one`/`_few`/`_many`/`_other` for Slavic languages).
3. Add `"<lang>"` to `Strings.Locales` in `windows/App/Strings.cs` (and plural rules in `Strings.PluralCategory` if your language uses forms beyond `one`/`other`), add the language + flag in `windows/App/LanguagePicker.cs`, and add `<lang>` to `ForbiddenByLocale` in `windows/Tests/LocalizationTests.cs`. If the language uses characters outside Western Latin, `Theme.cs` falls back to Georgia and Segoe UI automatically.
4. Run `dotnet test windows/KeepTomorrow.slnx`.

## Adding or improving an Apple translation

1. Add the new language code to `apple/App/Localizable.xcstrings` (in Xcode or directly in JSON) and to `CFBundleLocalizations` in `apple/project.yml`.
2. Add the language code and its forbidden medical-term regex to `scripts/check-apple-i18n.py`.
3. Run `python3 scripts/check-apple-i18n.py` (and `xcodegen generate` plus `xcodebuild` on macOS if available).

## Adding or improving a server email translation

1. Add the new language code to `LOCALES` in `server/src/email.ts` and all 6 email templates in `server/src/email-locales.ts`.
2. Add the matching GDPR consent wording to `CONSENT_BY_LOCALE` in `server/src/trusted.ts` (it must match the translated checkbox text on `website/<lang>/confirm.html` word for word).
3. Run `python3 scripts/build-site.py`, `python3 scripts/check-site.py`, and `cd server && npm run check && npm test`.

## Code and writing style

- Keep changes focused, small, and easy to audit. Avoid unused code and unnecessary dependencies.
- Add or update unit tests for behavioral changes.
- **User-facing wording rules** (checked by `scripts/check-site.py` for the website):
  - Never make medical or clinical claims (no "treatment", "therapy", "cure", "relapse prevention", or "guarantees"). KeepTomorrow is a self-exclusion and blocking tool.
  - Never use em dashes (Unicode U+2014) in user-facing copy; use commas, colons, parentheses, or short sentences instead.
  - Use LF line endings in website HTML files.

## Pull requests

1. Open an issue first for large features or architectural changes so we can agree on scope.
2. Keep each PR focused on one change and describe how you tested it.
3. Make sure all relevant CI checks pass.
4. All contributions are licensed under the project's [GPL-3.0](LICENSE) license.
