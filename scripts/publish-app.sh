#!/usr/bin/env bash
# Publishes a signed release APK as an app update (AppUpdates.kt):
#   dist/app/v1/KeepTomorrow-<versionCode>.apk  the APK
#   dist/app/v1/manifest                        its version, file name, size and SHA-256
# Upload the folder to the server, the APK first. Runs in WSL, with the Android SDK in ~/Android/Sdk.
set -euo pipefail
cd "$(dirname "$0")/.."

APK=${1:-android/app/build/outputs/apk/full/release/app-full-release.apk}
OUT=$PWD/dist/app/v1
TOOLS=$(ls -d ~/Android/Sdk/build-tools/*/ | sort -V | tail -1)
PACKAGE="name='app\.keeptomorrow' versionCode='([0-9]+)' versionName='([^']+)'"
# The release key's certificate, as on the home page under "Check your download". Phones refuse an update signed with any other key.
CERT=8177837cd7fcd72acdff46eaf2b080a797946c7984f4dd9d1911277053d7ec4d

refuse() { echo "Not published: $1" >&2; exit 1; }
[ -f "$APK" ] || refuse "$APK is missing. Build the release with the signing key first."
signer=$("$TOOLS/apksigner" verify --print-certs "$APK" 2>/dev/null) || refuse "$APK isn't signed."
# apksigner names signers by scheme ("Signer #1", "V3.0 Signer"); every one must be ours.
digests=$(grep -oE "certificate SHA-256 digest: [0-9a-f]+" <<<"$signer" | awk '{print $NF}' | sort -u)
[ "$digests" = "$CERT" ] || refuse "$APK isn't signed with the release key."
badging=$("$TOOLS/aapt2" dump badging "$APK")
grep -q "^application-debuggable" <<<"$badging" && refuse "$APK is a debug build."
[[ $badging =~ $PACKAGE ]] || refuse "$APK isn't KeepTomorrow."
code=${BASH_REMATCH[1]}
name=${BASH_REMATCH[2]}

rm -rf "$OUT"
mkdir -p "$OUT"
cp "$APK" "$OUT/KeepTomorrow-$code.apk"
cat > "$OUT/manifest" <<EOF
keeptomorrow-app 1
versionCode $code
versionName $name
file KeepTomorrow-$code.apk
size $(stat -c %s "$APK")
sha256 $(sha256sum "$APK" | cut -d' ' -f1)
EOF
echo "Published $name ($code) into $OUT"
