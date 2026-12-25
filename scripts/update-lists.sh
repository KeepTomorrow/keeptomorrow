#!/usr/bin/env bash
# Puts the blocklists into the Android assets, which both apps build from:
#   - HaGeZi's gambling list and its list of encrypted DNS, VPN and proxy services that could skip
#     the filter (too large and fast-changing to commit; their licence is committed)
#   - government blocklists of illegal gambling sites (gov_lists.py)
#   - our own lists from lists/private/, if it's there (it isn't public), with the gambling app list
# clean_lists.py then drops anything that would block a big platform. Our own lists are cleaned and
# hashed (hash_lists.py) in a temp folder, so they never reach the assets in plain text and can't
# be read out of the app.
set -euo pipefail
cd "$(dirname "$0")/.."

ASSETS=android/app/src/main/assets
HAGEZI=https://raw.githubusercontent.com/hagezi/dns-blocklists/main
HAGEZI_MIRROR=https://cdn.jsdelivr.net/gh/hagezi/dns-blocklists@main
PRIVATE=lists/private
TMP=$(mktemp -d)
trap 'rm -rf "$TMP"' EXIT

# Downloads to a temp file first, so a broken download keeps the previous file.
# Falls back to jsDelivr if raw.githubusercontent.com returns transient 503s.
fetch() {
  local path="$1" dest="$2"
  if ! curl -fsSL --retry 4 --retry-delay 2 --retry-all-errors "$HAGEZI/$path" -o "$TMP/download"; then
    curl -fsSL --retry 4 --retry-delay 2 --retry-all-errors "$HAGEZI_MIRROR/$path" -o "$TMP/download"
  fi
  mv "$TMP/download" "$dest"
}

mkdir -p "$ASSETS/blocklist" "$ASSETS/categories" "$ASSETS/licenses"
PYTHON=python3
if ! command -v python3 >/dev/null 2>&1 || ! python3 -c "" >/dev/null 2>&1; then
  PYTHON=python
fi
# Our own lists only go in hashed, so drop any plain copy an older run or a hand copy left there.
rm -f "$ASSETS"/blocklist/own-*.txt "$ASSETS"/categories/*.txt
fetch "wildcard/gambling-onlydomains.txt" "$ASSETS/blocklist/hagezi-gambling.txt"
fetch "wildcard/doh-vpn-proxy-bypass-onlydomains.txt" "$ASSETS/blocklist/hagezi-bypass.txt"
fetch "LICENSE" "$ASSETS/licenses/hagezi-gpl-3.0.txt"
for list in gambling bypass; do
  echo "HaGeZi $list: $(grep -cv '^#' "$ASSETS/blocklist/hagezi-$list.txt") domains"
done

"$PYTHON" -I scripts/gov_lists.py
"$PYTHON" -I scripts/clean_lists.py "$ASSETS"

if [ -d "$PRIVATE" ]; then
  mkdir "$TMP/blocklist" "$TMP/categories"
  cp "$PRIVATE/gambling-extra.txt" "$TMP/blocklist/own-gambling.txt"
  for category in crypto trading skins; do
    cp "$PRIVATE/$category.txt" "$TMP/categories/$category.txt"
  done
  "$PYTHON" -I scripts/clean_lists.py "$TMP"
  cp "$PRIVATE/gambling-apps.txt" "$TMP/categories/gambling-apps.txt" # Package names, not domains: not cleaned.
  "$PYTHON" -I scripts/hash_lists.py "$TMP"
  mv "$TMP"/blocklist/*.hashes "$ASSETS/blocklist/"
  mv "$TMP"/categories/*.hashes "$ASSETS/categories/"
  echo "Copied our own lists from $PRIVATE"
else
  echo "No $PRIVATE, so our own lists are left out and the apps offer no extra categories."
fi

date -u +%Y%m%d%H%M > "$ASSETS/lists.version" # Newer downloaded lists replace these (ListUpdates.kt).
