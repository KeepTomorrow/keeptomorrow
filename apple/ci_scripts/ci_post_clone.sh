#!/usr/bin/env bash
set -euo pipefail

# Xcode Cloud post-clone hook.
# Refreshes the public blocklists into DnsFilter/BundledLists and regenerates KeepTomorrow.xcodeproj.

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
  cp -R "$REPO_ROOT/android/app/src/main/assets/blocklist" "$DEST/"
  if [ -d "$REPO_ROOT/android/app/src/main/assets/categories" ]; then
    cp -R "$REPO_ROOT/android/app/src/main/assets/categories" "$DEST/"
  fi
  if [ -f "$REPO_ROOT/android/app/src/main/assets/lists.version" ]; then
    cp "$REPO_ROOT/android/app/src/main/assets/lists.version" "$DEST/"
  fi
fi

cd "$APPLE_DIR"
xcodegen generate
echo "Xcode project ready."
