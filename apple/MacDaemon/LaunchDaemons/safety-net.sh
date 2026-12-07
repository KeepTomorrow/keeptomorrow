#!/usr/bin/env bash
set -euo pipefail

# Offline safety net for macOS Strict mode.
# Runs hourly via LaunchDaemon as root. If KeepTomorrowDaemon stops updating
# heartbeat.json for longer than waitingDays, restores admin rights and clears PF rules.

HEARTBEAT="/Library/Application Support/KeepTomorrow/heartbeat.json"
DAEMON="/Library/PrivilegedHelperTools/KeepTomorrowDaemon"

[ -f "$HEARTBEAT" ] || exit 0

python3 - "$HEARTBEAT" "$DAEMON" <<'PY'
import datetime, json, subprocess, sys

hb_path, daemon_path = sys.argv[1], sys.argv[2]
with open(hb_path, "r", encoding="utf-8") as f:
    hb = json.load(f)

user = hb.get("user", "")
updated_raw = hb.get("updatedAt", "")
waiting_days = max(1, int(hb.get("waitingDays", 7)))
if not user or not updated_raw:
    sys.exit(0)

updated = datetime.datetime.fromisoformat(updated_raw.replace("Z", "+00:00"))
now = datetime.datetime.now(datetime.timezone.utc)
if (now - updated).total_seconds() >= waiting_days * 86400:
    if subprocess.call(["test", "-x", daemon_path]) == 0:
        subprocess.check_call([daemon_path, "--unlock", user])
    else:
        subprocess.call(["/usr/sbin/dseditgroup", "-o", "edit", "-a", user, "-t", "user", "admin"])
        subprocess.call(["/sbin/pfctl", "-a", "app.keeptomorrow", "-F", "all"])
        subprocess.call(["rm", "-f", "/etc/pf.anchors/app.keeptomorrow", hb_path])
PY
