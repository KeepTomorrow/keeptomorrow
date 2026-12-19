#!/usr/bin/env bash
# Signs the lists in the app's assets, for the apps to download (ListUpdates.kt):
#   dist/lists/v1/manifest      the version, then "<sha256> <size> <path>" per list file
#   dist/lists/v1/manifest.sig  Ed25519 signature with our list key (kept outside the repo)
#   dist/lists/v1/<sha256>      the files, named by their hash
# Upload the folder to the server as it is. Run scripts/update-lists.sh first, with lists/private
# in place: phones replace their whole set with this one, so an incomplete set isn't signed.
set -euo pipefail
shopt -s nullglob
cd "$(dirname "$0")/.."

KEY=$(realpath -m "${1:-../keeptomorrow-signing/lists-ed25519.pem}")
ROOT=$PWD
OUT=$PWD/dist/lists/v1
PREV=$(mktemp)
trap 'rm -f "$PREV"' EXIT
if [ -f "$OUT/stats.json" ]; then
  cp "$OUT/stats.json" "$PREV"
fi
cd android/app/src/main/assets
FILES=(blocklist/*.txt blocklist/*.hashes categories/*.hashes)

refuse() { echo "Not signed: $1" >&2; exit 1; }
for path in blocklist/{hagezi-gambling,hagezi-bypass,gov-pl,gov-it,gov-ch,gov-ro,gov-gr}.txt \
    blocklist/own-gambling.hashes categories/{crypto,trading,skins,gambling-apps}.hashes; do
  [ -f "$path" ] || refuse "$path is missing. Run scripts/update-lists.sh with lists/private in place."
done
(( $(stat -c %s blocklist/hagezi-gambling.txt) > 1000000 )) || refuse "the gambling list is too small."
PLAIN=(blocklist/own-*.txt categories/*.txt)
(( ${#PLAIN[@]} == 0 )) || refuse "${PLAIN[*]} not hashed. Run scripts/update-lists.sh again."
for path in "${FILES[@]}"; do # The app refuses the whole set if one entry breaks its rules (ListUpdates.parse).
  [[ $path =~ ^(blocklist|categories)/[a-z0-9-]+\.(txt|hashes)$ ]] || refuse "the app doesn't accept the name $path."
  size=$(stat -c %s "$path")
  (( size > 0 && size <= 64 << 20 )) || refuse "$path is empty or over 64 MiB."
done

rm -rf "$OUT"
mkdir -p "$OUT"
{
  echo "keeptomorrow-lists 1"
  echo "version $(cat lists.version)"
  for path in "${FILES[@]}"; do
    sum=$(sha256sum "$path" | cut -d' ' -f1)
    cp "$path" "$OUT/$sum"
    echo "$sum $(stat -c %s "$path") $path"
  done
} > "$OUT/manifest"
openssl pkeyutl -sign -inkey "$KEY" -rawin -in "$OUT/manifest" -out "$OUT/manifest.sig"
python3 -I "$ROOT/scripts/list_stats.py" "$PWD" "$OUT/stats.json" "$PREV"
echo "Signed ${#FILES[@]} list files into $OUT"
