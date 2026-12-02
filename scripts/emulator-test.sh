#!/usr/bin/env bash
# Tests the DNS filter on a throwaway emulator. Run inside WSL, one step at a time:
#   create, boot (run it in the background; it keeps the emulator running), install,
#   lock, lookups, delete
# Never look up gambling sites. The debug build blocks example.org as a harmless proof
# that our filter (not something else) is doing the blocking.
set -uo pipefail
cd "$(dirname "$0")/.."

SDK=$HOME/Android/Sdk
AVD=keeptomorrow-test
PKG=app.keeptomorrow
APK=android/app/build/outputs/apk/debug/app-debug.apk
ADB="$SDK/platform-tools/adb -s emulator-5560"

find_text() { # Prints the centre of the first element on screen whose text is exactly $1.
  $ADB shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1
  $ADB shell cat /sdcard/ui.xml | python3 -c '
import sys, re, xml.etree.ElementTree as ET
for n in ET.fromstring(sys.stdin.read()).iter("node"):
    if n.get("text") == sys.argv[1]:
        x1, y1, x2, y2 = map(int, re.findall(r"\d+", n.get("bounds"))); print((x1 + x2) // 2, (y1 + y2) // 2); break' "$1"
}

tap_text() {
  local xy
  xy=$(find_text "$1")
  [ -n "$xy" ] || { echo "Button not found: $1" >&2; return 1; }
  $ADB shell input tap $xy
}

lookup() { # ping only resolves the name here; ICMP itself doesn't work on the emulator.
  local out
  out=$($ADB shell "ping -c 1 -W 2 $1 2>&1 | head -1")
  case "$out" in
    *"unknown host"*) echo "$1: blocked" ;;
    PING*) echo "$1: resolves" ;;
    *) echo "$1: unclear ($out)" ;;
  esac
}

case "${1:-}" in
  create) # A Play Store image, so adb needs pairing like on a real phone.
    echo no | "$SDK/cmdline-tools/latest/bin/avdmanager" create avd -n $AVD \
      -k "system-images;android-36;google_apis_playstore;x86_64" >/dev/null 2>&1
    printf "hw.lcd.width=1080\nhw.lcd.height=2400\nhw.lcd.density=420\nhw.ramSize=2048\n" \
      >> "$HOME/.android/avd/$AVD.avd/config.ini" ;;
  boot)
    "$SDK/emulator/emulator" -avd $AVD -port 5560 -no-window -no-audio -no-boot-anim \
      -no-snapshot -wipe-data -gpu swiftshader_indirect ;;
  install)
    $ADB wait-for-device
    until [ "$($ADB shell getprop sys.boot_completed | tr -d '\r')" = 1 ]; do sleep 2; done
    $ADB install -r "$APK" ;;
  lock) # Quick path: device owner by adb (the app's own setup needs pairing), then lock with a waiting period.
    $ADB shell dpm set-device-owner $PKG/.lock.AdminReceiver >/dev/null || exit 1
    $ADB shell pm grant $PKG android.permission.POST_NOTIFICATIONS
    $ADB logcat -c
    $ADB shell am start -n $PKG/.MainActivity >/dev/null
    sleep 2
    tap_text "This is my own phone, and I understand the lock is hard to undo." && tap_text Continue || exit 1
    sleep 1
    tap_text "A waiting period" && tap_text Continue || exit 1
    sleep 1
    # Only builds with our own lists ask about the extra categories.
    if [ -n "$(find_text "Block more?")" ]; then tap_text Continue && sleep 1 || exit 1; fi
    tap_text "Lock now" || exit 1
    for _ in $(seq 60); do $ADB logcat -d -s FilterVpn | grep -q Loaded && break; sleep 1; done
    $ADB logcat -d -s FilterVpn | grep Loaded ;;
  lookups)
    for name in example.com example.org chrome.cloudflare-dns.com steampowered.com google.com; do
      lookup $name
    done ;;
  delete)
    $ADB emu kill >/dev/null 2>&1
    sleep 3
    "$SDK/cmdline-tools/latest/bin/avdmanager" delete avd -n $AVD ;;
  *) echo "usage: $0 create|boot|install|lock|lookups|delete" ;;
esac
