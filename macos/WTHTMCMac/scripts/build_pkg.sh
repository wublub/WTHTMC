#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
DIST_DIR="$ROOT_DIR/dist"
APP_DIR="$DIST_DIR/WTHTMC.app"
PKG_ROOT="$ROOT_DIR/.pkgroot"
PKG_PATH="$DIST_DIR/WTHTMC-mac.pkg"
IDENTIFIER="com.wthtmc.monitor"
VERSION="1.0.0"

"$ROOT_DIR/scripts/build_app.sh"

rm -rf "$PKG_ROOT" "$PKG_PATH"
mkdir -p "$PKG_ROOT/Applications"
ditto "$APP_DIR" "$PKG_ROOT/Applications/WTHTMC.app"

pkgbuild \
  --root "$PKG_ROOT" \
  --identifier "$IDENTIFIER" \
  --version "$VERSION" \
  --install-location "/" \
  "$PKG_PATH"

rm -rf "$PKG_ROOT"

echo "Built $PKG_PATH"
