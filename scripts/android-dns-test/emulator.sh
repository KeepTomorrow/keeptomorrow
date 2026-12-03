#!/usr/bin/env bash
# Run one command on a disposable Android emulator with a synthetic DNS upstream.
set -euo pipefail
die() { echo "$*" >&2; exit 1; }
[[ $# -ge 7 && $6 == -- ]] || die "Usage: $0 IMAGE_PACKAGE AVD_NAME ADB_PORT CONSOLE_PORT OUTPUT_DIRECTORY -- COMMAND [ARG...]"
if (( EUID != 0 )); then
    exec unshare -Urnpf --mount-proc --kill-child=TERM -- bash "$0" "$@"
fi
# PID 1 owns this namespace's children, including helpers forked by the emulator.
read -r inner outer count </proc/self/uid_map
[[ $$ == 1 && $inner == 0 && $outer != 0 && $count == 1 ]] || die "Run as an ordinary Linux user with unprivileged user and network namespaces enabled."
[[ $(ip -o link show | awk -F': ' '{print $2}') == lo ]] || die "Expected an isolated loopback interface."
ip link set lo up
[[ -z $(ip -4 route show default) && -z $(ip -6 route show default) ]] || die "Unexpected default route."
[[ -r /dev/kvm && -w /dev/kvm ]] || die "This user needs access to /dev/kvm."

image=$1
export KT_AVD=$2 KT_ADB_PORT=$3 KT_CONSOLE_PORT=$4 KT_OUT=$5
shift 6
[[ $KT_AVD =~ ^[A-Za-z0-9][A-Za-z0-9_-]*$ && $KT_OUT == /* ]] || die "Expected an AVD name and absolute output directory."
for port in "$KT_ADB_PORT" "$KT_CONSOLE_PORT"; do
    [[ $port =~ ^[1-9][0-9]{0,4}$ ]] && (( port >= 1024 && port < 65535 )) || die "Invalid port: $port"
done
(( KT_CONSOLE_PORT >= 5554 && KT_CONSOLE_PORT <= 5682 && KT_CONSOLE_PORT % 2 == 0 )) || die "Use an even emulator console port from 5554 to 5682."
(( KT_ADB_PORT != KT_CONSOLE_PORT && KT_ADB_PORT != KT_CONSOLE_PORT + 1 && KT_ADB_PORT != 17496 )) || die "Ports overlap."
if [[ $image =~ ^android-[0-9]+$ ]]; then image="system-images;$image;google_apis;x86_64"; fi
package_pattern='^system-images;android-[0-9]+;[[:alnum:]_-]+;[[:alnum:]_-]+$'
[[ $image =~ $package_pattern ]] || die "Expected an installed Android system image package."
sdk=${ANDROID_SDK_ROOT:-${ANDROID_HOME:-$HOME/Android/Sdk}}
export ANDROID_HOME="$sdk" ANDROID_SDK_ROOT="$sdk" KT_ADB="$sdk/platform-tools/adb"
[[ -d $sdk/${image//;/\/} && -x $KT_ADB ]] || die "Missing local SDK tools or image: $image"
src=$(cd -- "$(dirname -- "$0")" && pwd)
mkdir -p -- "$KT_OUT" "$HOME/.cache"
logs=(avd-create.log resolver.log report.log emulator.log adb.log)
for log in "${logs[@]}"; do
    [[ ! -e $KT_OUT/$log && ! -L $KT_OUT/$log ]] || die "Evidence already exists: $KT_OUT/$log"
done
for log in "${logs[@]}"; do (set -C; : > "$KT_OUT/$log"); done

scratch=$(mktemp -d -- "$HOME/.cache/kt-dns-avd.XXXXXXXX")
children=()
cleanup() {
    if (( ${#children[@]} )); then
        kill "${children[@]}" 2>/dev/null || true
        kill -KILL "${children[@]}" 2>/dev/null || true
        wait 2>/dev/null || true
    fi
    rm -rf -- "$scratch"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM HUP
export ANDROID_USER_HOME="$scratch/user" ANDROID_AVD_HOME="$scratch/avd" ANDROID_EMULATOR_HOME="$scratch/user"
export XDG_RUNTIME_DIR="$scratch/runtime" XDG_CACHE_HOME="$scratch/cache" TMPDIR="$scratch/tmp"
mkdir -m 700 -- "$ANDROID_USER_HOME" "$ANDROID_AVD_HOME" "$XDG_RUNTIME_DIR" "$XDG_CACHE_HOME" "$TMPDIR"
unset http_proxy https_proxy all_proxy HTTP_PROXY HTTPS_PROXY ALL_PROXY ADB_VENDOR_KEYS ANDROID_ADB_SERVER_ADDRESS
export ANDROID_ADB_SERVER_PORT=$KT_ADB_PORT ADB_SERVER_SOCKET="tcp:localhost:$KT_ADB_PORT"
export KT_SERIAL="emulator-$KT_CONSOLE_PORT" ADB_USB=0 ADB_EMU=0 ADB_LOCAL_TRANSPORT_MAX_PORT=0 ADB_MDNS=0 ADB_MDNS_AUTO_CONNECT=0
export ANDROID_SERIAL=$KT_SERIAL

python3 -u "$src/resolver.py" --port 53 >>"$KT_OUT/resolver.log" 2>&1 &
children+=($!)
python3 -u "$src/report.py" >>"$KT_OUT/report.log" 2>&1 &
children+=($!)
for log in resolver report; do
    for _ in {1..50}; do grep -q '^READY ' "$KT_OUT/$log.log" && break; sleep .1; done
    grep -q '^READY ' "$KT_OUT/$log.log" || die "$log failed to start (see $KT_OUT/$log.log)."
done
"$sdk/cmdline-tools/latest/bin/avdmanager" create avd --name "$KT_AVD" --package "$image" --device pixel_5 \
    <<<no >>"$KT_OUT/avd-create.log" 2>&1 || die "Could not create AVD (see $KT_OUT/avd-create.log)."
"$KT_ADB" -L "$ADB_SERVER_SOCKET" --one-device "$KT_SERIAL" server nodaemon >>"$KT_OUT/adb.log" 2>&1 &
adb_pid=$!; children+=("$adb_pid")
for _ in {1..50}; do
    kill -0 "$adb_pid" 2>/dev/null || die "ADB server exited (see $KT_OUT/adb.log)."
    if (: >/dev/tcp/127.0.0.1/"$KT_ADB_PORT") 2>/dev/null; then break; fi
    sleep .1
done
(: >/dev/tcp/127.0.0.1/"$KT_ADB_PORT") 2>/dev/null || die "ADB server did not start."
"$sdk/emulator/emulator" -avd "$KT_AVD" -port "$KT_CONSOLE_PORT" -accel on -memory 2048 -cores 2 \
    -no-window -no-audio -no-snapshot -no-boot-anim -gpu swiftshader_indirect \
    -dns-server 127.0.0.1 -feature -WiFiPacketStream -show-kernel >>"$KT_OUT/emulator.log" 2>&1 &
emulator_pid=$!; children+=("$emulator_pid")
adb=(timeout 5 "$KT_ADB" -P "$KT_ADB_PORT" -s "$KT_SERIAL")
# A fresh Android image decompresses its system modules on first boot.
deadline=$((SECONDS + 900))
until "${adb[@]}" emu avd name 2>/dev/null | tr -d '\r' | grep -Fx "$KT_AVD" >/dev/null; do
    kill -0 "$emulator_pid" 2>/dev/null && (( SECONDS < deadline )) || die "AVD console unavailable (see $KT_OUT/emulator.log)."
    sleep 1
done
until [[ $("${adb[@]}" shell getprop sys.boot_completed 2>/dev/null | tr -d '\r') == 1 ]]; do
    kill -0 "$emulator_pid" 2>/dev/null && (( SECONDS < deadline )) || die "AVD boot failed (see $KT_OUT/emulator.log)."
    # Register only the verified console and its adjacent loopback ADB port.
    if ! "${adb[@]}" get-state >/dev/null 2>&1; then
        "${adb[@]}" connect "emu:$KT_CONSOLE_PORT,$((KT_CONSOLE_PORT + 1))" >>"$KT_OUT/adb.log" 2>&1 || true
    fi
    sleep 2
done
"$@"
