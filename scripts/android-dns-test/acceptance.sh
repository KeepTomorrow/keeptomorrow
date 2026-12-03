#!/usr/bin/env bash
# Run inside emulator.sh on its fresh, disposable AVD.
set -euo pipefail

fail() { echo "FAIL $*" >&2; exit 1; }
[[ $# == 3 ]] || fail "usage: acceptance.sh /absolute/v3.apk /absolute/v4.apk /absolute/probe.apk"
for apk in "$@"; do
    [[ $apk == /* && -f $apk ]] || fail "expected an absolute path to each APK"
done
: "${KT_ADB:?}" "${KT_ADB_PORT:?}" "${KT_SERIAL:?}" "${KT_CONSOLE_PORT:?}" "${KT_AVD:?}" "${KT_OUT:?}"
[[ $KT_SERIAL == "emulator-$KT_CONSOLE_PORT" ]] || fail "serial does not match the emulator console"
pkg=app.keeptomorrow
baseline=05dd28635f45e029a5e87164dc8fe4c8e996a93d3963d542ce43d64c3322b7b0
report=$KT_OUT/report.log
resolver=$KT_OUT/resolver.log
[[ -f $report && -f $resolver ]] || fail "emulator wrapper must start both fixtures first"
if grep -Eq '^(PASS|FAIL)( |$)' "$report"; then fail "report log already contains a result"; fi
actual=$(sha256sum < "$1")
[[ ${actual%% *} == "$baseline" ]] || fail "unexpected published v3 SHA-256"

device=("$KT_ADB" -P "$KT_ADB_PORT" -s "$KT_SERIAL")
adb() { "${device[@]}" "$@"; }
quick_adb() { timeout -k 2 15 "${device[@]}" "$@"; }
prop() { adb shell getprop "$1" | tr -d '\r'; }
version() {
    adb shell dumpsys package "$pkg" | sed -nE 's/^[[:space:]]*versionCode=([0-9]+).*/\1/p'
}

echo "Checking fresh emulator identity and ownership"
[[ $(prop ro.kernel.qemu) == 1 || $(prop ro.boot.qemu) == 1 ]] || fail "expected an Android emulator"
avd=$(adb emu avd name | tr -d '\r')
[[ ${avd%%$'\n'*} == "$KT_AVD" ]] || fail "wrong AVD"
installed=$(adb shell pm list packages "$pkg" | tr -d '\r')
[[ -z $installed ]] || fail "expected a fresh AVD without KeepTomorrow packages"
owners=$(adb shell dpm list-owners 2>&1 || true)
if ! grep -Eiq '^[[:space:]]*(no owners|0 owners)' <<< "$owners"; then
    # Older Android releases only expose owner state through dumpsys.
    policies=$(adb shell dumpsys device_policy)
    [[ $policies == *"Device Policy Manager"* ]] || fail "could not read device policy state"
    if grep -Eq '^[[:space:]]*(Device Owner:|Profile Owner[ (:])' <<< "$policies"; then
        fail "AVD already has an owner"
    fi
fi

if adb shell 'command -v nc' >/dev/null 2>&1; then
    echo "Checking the emulator's local report route"
    # Wi-Fi association and DHCP can finish after Android reports boot complete.
    deadline=$((SECONDS + 120))
    while true; do
        response=$(printf 'GET / HTTP/1.0\r\nHost: 10.0.2.2\r\nConnection: close\r\n\r\n' |
            timeout 12 "$KT_ADB" -P "$KT_ADB_PORT" -s "$KT_SERIAL" shell -T nc -w 5 10.0.2.2 17496 2>/dev/null) || true
        [[ $response == HTTP/*" 501 "* ]] && break
        (( SECONDS < deadline )) || fail "could not reach the local report receiver before enrollment"
        sleep 2
    done
else
    echo "Android image has no nc; report-route preflight unavailable"
fi

echo "Installing published v3 and verifying the signed in-place upgrade"
adb install "$1"
[[ $(version) == 3 ]] || fail "baseline package version is not 3"
adb install -r "$2"
[[ $(version) == 4 ]] || fail "upgraded package version is not 4"
echo "Verified versionCode 3 to 4; Android accepted the update signature"
adb install "$3"
api=$(prop ro.build.version.sdk)
[[ $api =~ ^[0-9]+$ ]] || fail "missing Android API level"
# Return only the matching control. Never log the full hierarchy.
control() {
    quick_adb shell uiautomator dump /data/local/tmp/kt-dns-ui.xml >/dev/null 2>&1 || return 1
    quick_adb exec-out cat /data/local/tmp/kt-dns-ui.xml | python3 -c '
import re, sys, xml.etree.ElementTree as ET
try:
    root = ET.parse(sys.stdin)
except ET.ParseError:
    sys.exit(1)
for node in root.iter("node"):
    label = node.get("text", "")
    if node.get("package") != sys.argv[1]:
        continue
    if label not in sys.argv[2:] and node.get("resource-id") not in sys.argv[2:]:
        continue
    bounds = re.fullmatch(r"\[(\d+),(\d+)\]\[(\d+),(\d+)\]", node.get("bounds", ""))
    if bounds and node.get("enabled") == "true":
        x1, y1, x2, y2 = map(int, bounds.groups())
        if x1 < x2 and y1 < y2:
            print((x1+x2)//2, (y1+y2)//2, label)
            sys.exit(0)
sys.exit(1)
' "$@"
}
element() {
    local until=$((SECONDS + 90)) target
    while (( SECONDS < until )); do
        if target=$(control "$pkg" "$@"); then
            echo "$target"
            return
        fi
        sleep 0.3
    done
    fail "could not find app control: $*"
}
tap() {
    local target x y label
    target=$(element "$1")
    read -r x y label <<< "$target"
    adb shell input tap "$x" "$y"
}

focus() { quick_adb shell dumpsys window | sed -n '/mCurrentFocus=/p'; }
echo "Waiting for the stock launcher and fresh account service before enrollment"
quick_adb shell input keyevent KEYCODE_WAKEUP
quick_adb shell wm dismiss-keyguard
quick_adb shell input keyevent KEYCODE_HOME
system_ui_anr='Application Not Responding: com.android.systemui}'
waited=false
retried=false
deadline=$((SECONDS + 150))
while true; do
    (( SECONDS < deadline )) || fail "stock launcher and account service did not become ready"
    window=$(focus) || window=
    home=$(quick_adb shell cmd package resolve-activity --brief --user 0 -a android.intent.action.MAIN \
        -c android.intent.category.HOME | tr -d '\r' | tail -1) || home=
    if [[ $window == *"$system_ui_anr"* && $waited == false ]]; then
        if target=$(control android android:id/aerr_wait) && [[ $(focus) == *"$system_ui_anr"* ]]; then
            read -r x y _ <<< "$target"
            quick_adb shell input tap "$x" "$y"
            waited=true
        fi
    elif [[ $home == */* && $home != *FallbackHome && ${home%%/*} =~ ^[[:alnum:]_.]+$ && $window == *" u0 ${home%%/*}/"* ]]; then
        accounts=$(quick_adb shell dumpsys account | tr -d '\r' | sed -nE 's/^ *Accounts: ([0-9]+) *$/\1/p') || accounts=
        if [[ -n $accounts ]]; then
            [[ $accounts == 0 ]] || fail "expected a fresh AVD with zero accounts"
            if owner=$(quick_adb shell dpm set-device-owner "$pkg/.lock.AdminReceiver" 2>&1) && [[ $owner == *'Success:'* ]]; then
                break
            fi
            [[ $owner == *'there are already some accounts on the device'* ]] || fail "Android refused device-owner enrollment"
            [[ $retried == false ]] || fail "Android still reports accounts during enrollment"
            echo "Android account service is starting; rechecking before one enrollment retry"
            retried=true
        fi
    fi
    sleep 2
done
if (( api >= 33 )); then adb shell pm grant "$pkg" android.permission.POST_NOTIFICATIONS; fi
adb shell am start -W -n "$pkg/.MainActivity" >/dev/null

echo "Selecting the normal waiting-period lock on Android API $api"
element "What it blocks" >/dev/null
size=$(adb shell wm size | tr -d '\r' | sed -nE 's/.*size: ([0-9]+)x([0-9]+)/\1 \2/p' | tail -1)
read -r width height <<< "$size"
adb shell input swipe "$((width / 2))" "$((height * 7 / 10))" "$((width / 2))" "$((height / 5))" 350
tap "This is my own phone, and I understand the lock is hard to undo."
tap "Continue"
tap "A waiting period"
tap "Continue"
target=$(element "Block more?" "Lock now")
read -r x y label <<< "$target"
if [[ $label == "Block more?" ]]; then
    tap "Continue"
    target=$(element "Lock now")
    read -r x y label <<< "$target"
fi
echo "Starting the probe and confirming Lock now"
adb shell am instrument -e awaitVpn true -e report true "$pkg.dnstest/.Probe"
# Lock can disconnect the final input command. Its outcome is verified by the probe.
adb shell input tap "$x" "$y" || echo "Lock tap disconnected"

echo "Waiting for the local probe report"
deadline=$((SECONDS + 360))
while (( SECONDS < deadline )); do
    if grep -q '^LEAK ' "$resolver"; then fail "blocked canary reached the fixture"; fi
    if grep -q '^FAIL\( \|$\)' "$report"; then
        grep '^FAIL\( \|$\)' "$report" >&2
        exit 1
    fi
    if grep -qx PASS "$report"; then
        for transport in UDP TCP; do
            for record in 'allowed.test A' 'allowed.test AAAA' 'large.test TXT'; do
                grep -Fxq "$transport $record" "$resolver" || fail "missing resolver record: $transport $record"
            done
        done
        echo "PASS IPv4 and IPv6 probes; upstream UDP and TCP A, AAAA and TXT; zero canary queries"
        exit 0
    fi
    sleep 1
done
fail "timed out waiting for the local report"
