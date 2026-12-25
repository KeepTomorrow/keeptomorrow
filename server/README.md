# KeepTomorrow server

One Cloudflare Worker serves the website (`../website`), the JSON API under `/api/`, signed list updates under `/lists/v1/`, and app updates under `/app/v1/` (Android) and `/windows/v1/`. Data lives in D1, lists and app updates in R2, and emails go out through Resend's HTTP API. There are no runtime dependencies.

## What it keeps

- The trusted person's email address, when they confirmed and what they agreed to, and an optional first name the user picks for the emails.
- Per device: a random id, a hash of its secret, platform, lock mode, lock state and the time of the last check-in. How long protection was off is used for the email and not kept.
- Reports: only the domain name, a count and the first and last time.
- Download count: one running total of how often `/download` was opened, with no user data.

Never IP addresses, browsing, which sites were blocked, or phone numbers. Removing the lock deletes the device and the trusted person's address, and so do 90 days without a check-in. Stopping emails deletes the address too, and unconfirmed addresses are deleted after 7 days.

## API

JSON in and out. Errors are `{"error": "..."}` with a 4xx or 5xx status. Times are ISO 8601 in UTC. A body over 4 KB gets `413`, and one that isn't a JSON object gets `400`.

### Devices

A device registers when it locks and keeps the secret where the user can't read it (the app's private storage, or `C:\ProgramData\KeepTomorrow` for the Windows service); the server keeps only its hash. Every other device call sends it as `Authorization: Bearer <secret>`. A missing or wrong secret, or an unknown id, gets `401 {"error": "unauthorized"}`. Devices silent for 90 days are deleted without an email, so a device that gets `401` registers again.

| Call | Body | Answer |
|---|---|---|
| `POST /api/devices` | `{"platform": "android" or "windows", "mode": "trusted" or "waiting"}` | `201 {"id", "secret"}` |
| `GET /api/devices/<id>` | | `200`, see below |
| `PATCH /api/devices/<id>` | `{"mode"}` | `200 {"ok": true}` |
| `DELETE /api/devices/<id>` | | `200 {"ok": true}` |
| `POST /api/devices/<id>/check-in` | `{"off_minutes"}` (optional) | `200 {"ok": true}` |
| `POST /api/devices/<id>/events` | `{"type": "unlock_requested", "days": 0 to 60}` or `{"type": "unlock_cancelled"}` | `200 {"ok": true}` |
| `PUT /api/devices/<id>/trusted` | `{"email", "name" (optional), "locale" (optional)}` | `200 {"ok": true}` |

- **Status:** `{"platform", "mode", "unlock_ready_at", "trusted": {"email", "name", "confirmed"}}`. `trusted` is `null` when there is none, and `unlock_ready_at` when nothing is requested.
- **Mode:** sent after the user changed who can unlock. `waiting` ends the trusted person.
- **Delete:** the lock was removed. A confirmed trusted person gets an email, then everything about the device is deleted.
- **Check-in:** once a day while locked. After about 48 hours without one, a confirmed trusted person gets one "check-ins stopped" email; the next check-in re-arms it. Android adds `off_minutes`, how long protection was off since its last check-in. From 360 a confirmed trusted person gets a "protection was off" email (`502` if it fails, so the device reports it again). Someone who confirmed before these emails existed is asked once instead; agreeing on the `/confirm` page adds them.
- **Events:** `unlock_requested` stores when the unlock is ready and emails a confirmed trusted person (in trusted-person mode, that's the 30-day escape). `days` is the wait still to come, 0 if it's already over. A request stays pending until `unlock_cancelled`, even once its wait is over, so repeating it changes nothing and sends no email. Devices drop a request 2 days after it's ready, so a new request replaces one older than that, in case its cancel never arrived. Send `unlock_cancelled` when the request is cancelled or used up. At most 3 unlock emails per device a day (UTC); later requests are recorded without one.
- **Trusted person:** only for trusted-person locks (else `409`). The address is lowercased; `name` is the user's first name for the emails (letters, spaces, hyphens and apostrophes, up to 40). Bad input gets `400 {"error": "invalid email"}` or `{"error": "invalid name"}`. It replaces the trusted person and sends the address a confirm email with a `/confirm?token=...` link. Anyone could type in an address, so that email carries no name, and nothing about the lock is emailed until they confirm; if an unlock is pending then, confirming emails them about it. A new address ends the previous person first, even if its confirm email can't go out; the same address after it was confirmed only changes the name and sends nothing. At most 5 confirm emails per device and 3 per mailbox in 24 hours (an address counts without its `+tag`, and a Gmail address without dots), and 50 a day (UTC) in all, then `429`.
- **`502 {"error": "email not sent"}`:** Resend didn't take the email, so the call didn't go through; try again later.

### Trusted person

The emails link to the website's `/confirm?token=...` and `/stop?token=...` pages. Mail scanners open links, so the pages only call the API when the person presses a button.

| Call | Body | Answer |
|---|---|---|
| `POST /api/trusted/confirm` | `{"token", "locale" (optional)}` | `200 {"ok": true}` |
| `POST /api/trusted/stop` | `{"token"}` | `200 {"ok": true}` |

A token that isn't 64 hex characters gets `400 {"error": "invalid token"}`. Confirm answers `404 {"error": "link not valid"}` for a token that's unknown, replaced, stopped or whose lock was removed, and stop when the address is already deleted. Confirming twice is fine. If the email about a pending unlock fails, confirm answers `502` and can be tried again.

Confirming stores the consent the confirm page shows, which must match `CONSENT_BY_LOCALE[locale]` in `src/trusted.ts` word for word (checked by tests and `scripts/check-site.py`). Supported locales are `en`, `de`, `da`, `es`, `fr`, `it`, `pt`, `nl`, `sv`, `nb`, `fi`, `pl`, `cs`, `tr`, `ru` and `uk` (`no` normalizes to `nb`; unknown or omitted locales fall back to `en`).

Emails are plain text in the trusted person's language and about the lock only: the confirm link (`/<lang>/confirm?token=...` or `/confirm?token=...` for English), an unlock was requested, the lock was removed, protection was off and check-ins stopped. The alerts carry a stop link; "the lock was removed" is the last one, sent as the address is deleted.

### Reports

`POST /api/report` with `{"domain": "example.com"}` answers `200 {"ok": true}`. Anything but a plain lowercase domain name (a scheme, port, path, IP address or uppercase letter) gets `400 {"error": "invalid domain"}`.

### Stats

`GET /api/stats` (cached for 1 minute) returns `{"blocked", "added", "updatedAt", "downloads"}` for the home page's top bar: blocklist numbers from `v1/stats.json` in R2 (written by `scripts/publish-lists.sh`, falling back to `v1/manifest`'s version time) and the anonymous download count from D1.

### Lists

`GET /lists/v1/manifest` and `/lists/v1/manifest.sig` (cached for 5 minutes) and `/lists/v1/<sha256>` (cached for good, since the name is the content's hash) come from the R2 bucket's `v1/` folder. They carry an `ETag`, and `If-None-Match` gets `304`. Anything else is `404`; the bucket is never listed.

### App updates

`GET /app/v1/manifest` (cached for 5 minutes) and `/app/v1/KeepTomorrow-<versionCode>.apk` (cached for good) come from the bucket's `app/v1/` folder, with `ETag` and `304` as above. The manifest is plain text from `scripts/publish-app.sh`:

```
keeptomorrow-app 1
versionCode 2
versionName 1.0.0-beta.1
file KeepTomorrow-2.apk
size 8812345
sha256 <64 hex characters>
```

The Android app checks it daily while locked and installs a newer version itself, as device owner. The manifest isn't signed: Android only installs an update signed with the app's own key.

`GET /download` redirects (`302`, `Cache-Control: no-store`) to the APK the manifest names and increments the download counter; without a manifest it's `404`.

### Windows updates

`GET /windows/v1/manifest` and `/windows/v1/manifest.sig` (cached for 5 minutes) and `/windows/v1/KeepTomorrow-<version>-setup.exe` (cached for good) come from the bucket's `windows/v1/` folder, with `ETag` and `304` as above. The manifest is plain text from `scripts/publish-windows.ps1`, signed with our Windows update key (Ed25519):

```
keeptomorrow-windows 1
version 1.0.0
file KeepTomorrow-1.0.0-setup.exe
size 42196513
sha256 <64 hex characters>
```

The Windows service checks it daily and runs a newer setup silently, as SYSTEM, also while the PC is locked. That's why it's signed.

## Develop

Needs Node 22.12 or newer and npm 11 (`npm install` crashes with npm 10.9).

```bash
cd server
npm install
npm test        # in the Workers runtime, with D1 and R2 in memory and Resend mocked
npm run check   # TypeScript
```

A local server for the Android emulator (debug builds call `http://10.0.2.2:8787`, which is localhost on the machine that runs the emulator):

```bash
echo DEV_LOG_EMAIL=1 > .dev.vars   # gitignored
npx wrangler d1 migrations apply keeptomorrow --local
npx wrangler dev
```

`DEV_LOG_EMAIL=1` makes `wrangler dev` print emails, links included, instead of sending them, so you can confirm a trusted person without a Resend key. Never set it in `wrangler.jsonc` or as a secret. Without it or a real `RESEND_API_KEY`, calls that send email answer `502`.

## Set up and deploy

1. `npx wrangler login`
2. `npx wrangler d1 create keeptomorrow`, then put the printed `database_id` into `wrangler.jsonc`.
3. `npx wrangler d1 migrations apply keeptomorrow --remote` (again whenever `migrations/` changes, before deploying).
4. `npx wrangler r2 bucket create keeptomorrow-lists`
5. Verify the sending domain in Resend, and set `SITE_URL`, `EMAIL_FROM` and the route's domain in `wrangler.jsonc`.
6. `npx wrangler secret put RESEND_API_KEY`
7. `npm run deploy`
8. In the Cloudflare dashboard, add a rate-limiting rule for `POST /api/devices`, `PUT /api/devices/*/trusted` and `POST /api/report`. The server keeps no IP addresses, so it can't limit per sender itself.

### Publishing lists

After `scripts/update-lists.sh` and `scripts/publish-lists.sh`, upload `dist/lists/v1/`, the manifest last, so a client never gets a manifest whose files aren't there yet:

```bash
cd server
for f in ../dist/lists/v1/*; do
  name=$(basename "$f")
  case $name in manifest*) continue ;; esac
  npx wrangler r2 object put "keeptomorrow-lists/v1/$name" --file "$f" --remote
done
npx wrangler r2 object put keeptomorrow-lists/v1/manifest.sig --file ../dist/lists/v1/manifest.sig --remote
npx wrangler r2 object put keeptomorrow-lists/v1/manifest --file ../dist/lists/v1/manifest --remote
```

### Publishing an app update

Raise `versionCode` and `versionName` in `android/app/build.gradle.kts`, build the signed release, run `scripts/publish-app.sh` in WSL, then upload the APK and, last, the manifest:

```bash
cd server
apk=$(cd ../dist/app/v1 && ls KeepTomorrow-*.apk)
npx wrangler r2 object put "keeptomorrow-lists/app/v1/$apk" --file "../dist/app/v1/$apk" --remote
npx wrangler r2 object put keeptomorrow-lists/app/v1/manifest --file ../dist/app/v1/manifest --remote
```

Locked phones install it within a day on Wi-Fi, or within about a week on mobile data. Phones never install a lower version, so fix a bad release with a higher one.

### Publishing a Windows update

Build, test and sign the release as described in [Windows release signing](../windows/SIGNING.md). Stage the blocker with `scripts\publish-windows.ps1`, or pass `-PhoneSetup` to stage the Android phone helper. For each approved release, upload the EXE first, then the signature, then the manifest. Keep each versioned EXE immutable.

```bash
cd server
setup=$(sed -n 's/^file //p' ../dist/windows/v1/manifest)
npx wrangler r2 object put "keeptomorrow-lists/windows/v1/$setup" --file "../dist/windows/v1/$setup" --remote
npx wrangler r2 object put keeptomorrow-lists/windows/v1/manifest.sig --file ../dist/windows/v1/manifest.sig --remote
npx wrangler r2 object put keeptomorrow-lists/windows/v1/manifest --file ../dist/windows/v1/manifest --remote
```

PCs install it within a day. A setup that fails puts the old version back and is tried again a day later, so fix a bad release with a higher version.

The Android phone helper uses the same upload order under `phone-setup/v1/` in R2, from `dist/phone-setup/v1/`. The website always links to both downloads and probes `HEAD /download/windows` and `HEAD /download/phone-setup` independently. The server answers 404 unless the production-signed manifest names an existing EXE with the matching size and SHA-256, and the page then replaces that link with a note. A GET downloads that versioned file. Installed blockers still use `/windows/v1/` for automatic updates.
