#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
DIST_DIR="$ROOT_DIR/dist"
APP_DIR="$DIST_DIR/WTHTMC.app"
DMG_PATH="$DIST_DIR/WTHTMC-mac.dmg"

"$ROOT_DIR/scripts/build_app.sh"

rm -f "$DMG_PATH"
hdiutil create \
  -volname "WTHTMC" \
  -srcfolder "$APP_DIR" \
  -ov \
  -format UDZO \
  "$DMG_PATH"

echo "Built $DMG_PATH"
