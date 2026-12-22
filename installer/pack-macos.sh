#!/usr/bin/env bash
# สร้าง NightCampFarm.app สำหรับ macOS (osx-arm64 / osx-x64) แล้วห่อเป็นไฟล์ .zip พร้อมแจกบน GitHub Releases
# วิธีใช้: bash installer/pack-macos.sh <osx-arm64|osx-x64> <version> <out-dir>
set -euo pipefail

RID="${1:-osx-arm64}"
VER="${2:-}"
OUT_DIR="${3:-./dist-macos}"

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
if [[ -z "$VER" ]]; then
  VER="$(python3 -c "import xml.etree.ElementTree as ET; print(ET.parse('$ROOT_DIR/Directory.Build.props').findtext('.//Version').strip())")"
fi

ARCH="${RID#osx-}"
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

PUB_DIR="$WORK_DIR/publish"
STAGE_DIR="$WORK_DIR/stage"
APP_DIR="$STAGE_DIR/NightCampFarm.app"

echo "==> Publishing NightCamp.Desktop ($RID, v$VER)..."
dotnet publish "$ROOT_DIR/src/NightCamp.Desktop" \
  -c Release \
  -r "$RID" \
  --self-contained true \
  -p:DebugType=none \
  -o "$PUB_DIR"

mkdir -p "$APP_DIR/Contents/MacOS" "$APP_DIR/Contents/Resources"
cp -R "$PUB_DIR"/. "$APP_DIR/Contents/MacOS/"
cp "$ROOT_DIR/installer/วิธีใช้.md" "$STAGE_DIR/วิธีใช้.md"
chmod +x "$APP_DIR/Contents/MacOS/NightCamp.Desktop"

# แปลง app.ico เป็น app.icns เมื่อรันบน macOS (ใช้ sips + iconutil ของระบบ)
ICO="$ROOT_DIR/src/NightCamp.Desktop/app.ico"
if command -v sips >/dev/null 2>&1 && command -v iconutil >/dev/null 2>&1 && [[ -f "$ICO" ]]; then
  ICONSET="$WORK_DIR/app.iconset"
  mkdir -p "$ICONSET"
  BASE_PNG="$WORK_DIR/base.png"
  if sips -s format png "$ICO" --out "$BASE_PNG" >/dev/null 2>&1; then
    for sz in 16 32 128 256 512; do
      sips -z "$sz" "$sz" "$BASE_PNG" --out "$ICONSET/icon_${sz}x${sz}.png" >/dev/null 2>&1 || true
      sz2=$((sz * 2))
      sips -z "$sz2" "$sz2" "$BASE_PNG" --out "$ICONSET/icon_${sz}x${sz}@2x.png" >/dev/null 2>&1 || true
    done
    iconutil -c icns "$ICONSET" -o "$APP_DIR/Contents/Resources/app.icns" >/dev/null 2>&1 || true
  fi
fi

cat > "$APP_DIR/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key>
  <string>Night Camp Farm</string>
  <key>CFBundleDisplayName</key>
  <string>Night Camp Farm</string>
  <key>CFBundleIdentifier</key>
  <string>app.nightcamp.farm</string>
  <key>CFBundleVersion</key>
  <string>${VER}</string>
  <key>CFBundleShortVersionString</key>
  <string>${VER}</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleExecutable</key>
  <string>NightCamp.Desktop</string>
  <key>CFBundleIconFile</key>
  <string>app</string>
  <key>LSMinimumSystemVersion</key>
  <string>12.0</string>
  <key>NSHighResolutionCapable</key>
  <true/>
</dict>
</plist>
EOF

# Ad-hoc sign บน macOS (Apple Silicon บังคับให้ไบนารีมี signature)
if command -v codesign >/dev/null 2>&1; then
  codesign --force --deep --sign - "$APP_DIR"
fi

mkdir -p "$OUT_DIR"
OUT_ABS="$(cd "$OUT_DIR" && pwd)"
ZIP_PATH="$OUT_ABS/NightCampFarm-macOS-${ARCH}-v${VER}.zip"
rm -f "$ZIP_PATH"

if command -v ditto >/dev/null 2>&1; then
  ditto -c -k --sequesterRsrc --keepParent "$APP_DIR" "$ZIP_PATH"
else
  (cd "$STAGE_DIR" && zip -qry "$ZIP_PATH" "NightCampFarm.app")
fi

echo "==> Created $ZIP_PATH"
