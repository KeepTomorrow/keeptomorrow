#!/usr/bin/env bash
# Build the standalone test APK with the Linux Android SDK and a disposable key.
set -euo pipefail
output=${1:?usage: build-probe.sh output.apk}
src=$(cd "$(dirname "$0")" && pwd)
sdk=${ANDROID_SDK_ROOT:-${ANDROID_HOME:-$HOME/Android/Sdk}}
bt=$(find "$sdk/build-tools" -mindepth 1 -maxdepth 1 -type d | sort -V | tail -1)
platform=$(find "$sdk/platforms" -name android.jar | sort -V | tail -1)
temp=$(mktemp -d)
trap 'rm -rf -- "$temp"' EXIT

mkdir "$temp/classes"
javac --release 8 -classpath "$platform" -d "$temp/classes" "$src/Probe.java"
jar cf "$temp/classes.jar" -C "$temp/classes" .
"$bt/d8" --min-api 29 --lib "$platform" --output "$temp" "$temp/classes.jar"
"$bt/aapt2" link -I "$platform" --manifest "$src/AndroidManifest.xml" -o "$temp/probe.apk"
jar uf "$temp/probe.apk" -C "$temp" classes.dex
"$bt/zipalign" -f 4 "$temp/probe.apk" "$temp/aligned.apk"
keytool -genkeypair -keystore "$temp/probe.p12" -storetype PKCS12 -storepass fixture \
    -alias fixture -keyalg RSA -keysize 2048 -validity 2 -dname "CN=DNS test fixture"
"$bt/apksigner" sign --ks "$temp/probe.p12" --ks-pass pass:fixture --v4-signing-enabled false \
    --out "$output" "$temp/aligned.apk"
"$bt/apksigner" verify "$output"
