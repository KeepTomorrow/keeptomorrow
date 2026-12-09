#!/usr/bin/env bash
set -euo pipefail

# Xcode Cloud post-clone hook.
# Refreshes the public blocklists, compiles compact memory-mapped .ktidx files into
# DnsFilter/BundledLists, and regenerates KeepTomorrow.xcodeproj.

REPO_ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
APPLE_DIR="$REPO_ROOT/apple"

if ! command -v xcodegen >/dev/null 2>&1; then
  brew install xcodegen
fi

if [ -x "$REPO_ROOT/scripts/update-lists.sh" ] || [ -f "$REPO_ROOT/scripts/update-lists.sh" ]; then
  echo "Fetching public blocklists..."
  (cd "$REPO_ROOT" && bash scripts/update-lists.sh) || echo "List fetch skipped (will fall back to runtime signed updates)."
fi

DEST="$APPLE_DIR/DnsFilter/BundledLists"
mkdir -p "$DEST"
if [ -d "$REPO_ROOT/android/app/src/main/assets/blocklist" ]; then
  rm -rf "$DEST/blocklist" "$DEST/categories" "$DEST/lists.version"
  python3 -I "$REPO_ROOT/scripts/build-apple-index.py" "$REPO_ROOT/android/app/src/main/assets" "$DEST"
fi

cd "$APPLE_DIR"
xcodegen generate
echo "Xcode project ready."
