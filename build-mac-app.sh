#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")" && pwd)"
DOTNET_BIN="${DOTNET_BIN:-$(command -v dotnet || printf '%s' "$HOME/.dotnet/dotnet")}"
test -x "$DOTNET_BIN" || { echo '请先安装 .NET 10 SDK'; exit 1; }
DEST="$ROOT_DIR/dist/BetterGI.app"
mkdir -p "$ROOT_DIR/dist"
STAGE="$(mktemp -d "$ROOT_DIR/dist/.package.XXXXXX")"
trap 'rm -rf "$STAGE"' EXIT
APP_DIR="$STAGE/BetterGI.app"
CONTENTS="$APP_DIR/Contents"
MACOS_DIR="$CONTENTS/MacOS"
RES_DIR="$CONTENTS/Resources"

echo "[1/5] Compiling libBgiMacNative.dylib (arm64)..."
clang -fobjc-arc -shared -fPIC -O2 -Wno-deprecated-declarations -Wno-unused-parameter \
  -framework Foundation \
  -framework AppKit \
  -framework CoreGraphics \
  -framework ApplicationServices \
  -framework ScreenCaptureKit \
  -framework CoreMedia \
  -framework CoreVideo \
  -o "$ROOT_DIR/MacNative/libBgiMacNative.dylib" \
  "$ROOT_DIR/MacNative/BgiMacNative.m"

echo "[2/5] Building BetterGenshinImpact.Mac (Release, osx-arm64)..."
"$DOTNET_BIN" build "$ROOT_DIR/BetterGenshinImpact.Mac/BetterGenshinImpact.Mac.csproj" \
  -c Release --nologo -clp:ErrorsOnly ${1+"$@"}

BUILD_OUT="$ROOT_DIR/BetterGenshinImpact.Mac/bin/Release/net10.0/osx-arm64"

echo "[3/5] Building the one-dragon worker..."
"$DOTNET_BIN" build "$ROOT_DIR/MacDaily/Daily.csproj" -c Release -p:BH="$BUILD_OUT" --nologo -clp:ErrorsOnly ${1+"$@"}
WORKER="$ROOT_DIR/MacDaily/bin/Release/net10.0"
echo "[4/5] Packaging $APP_DIR ..."
mkdir -p "$MACOS_DIR" "$RES_DIR"
python3 "$ROOT_DIR/Build/Scripts/mac_bundle.py" prepare "$BUILD_OUT" "$APP_DIR"
# 日常只绑定这一份窗口库，缺失任何接口时不能切回桌面键鼠。
xcrun clang -O2 -dynamiclib -fobjc-arc -arch arm64 -install_name @rpath/libBgiWindowOnly.dylib \
  -framework Foundation -framework AppKit -framework CoreGraphics -framework ScreenCaptureKit \
  -framework CoreMedia -framework CoreVideo "$ROOT_DIR/MacNative/BgiWindowOnly.m" \
  -o "$MACOS_DIR/libBgiWindowOnly.dylib"
cp "$WORKER"/Daily.{dll,deps.json,runtimeconfig.json} "$MACOS_DIR/"
cp "$ROOT_DIR/BetterGenshinImpact/Resources/Images/logo.png" "$RES_DIR/logo.png" 2>/dev/null || true
mkdir -p "$RES_DIR/Daily"
xcrun swiftc -O "$ROOT_DIR/BetterGenshinImpact.Mac/Daily/render_report.swift" -o "$MACOS_DIR/render_report"
cp "$ROOT_DIR"/BetterGenshinImpact.Mac/Daily/*.py "$ROOT_DIR"/BetterGenshinImpact.Mac/Daily/{exception.txt,run.sh,requirements.txt,notify-defaults.json} "$RES_DIR/Daily/"
mkdir -p "$RES_DIR/Daily/playcover_input"
cp "$ROOT_DIR"/BetterGenshinImpact.Mac/Daily/playcover_input/{*.py,LICENSE.UnideskInput} "$RES_DIR/Daily/playcover_input/"
chmod +x "$RES_DIR/Daily/run.sh"
chmod +x "$MACOS_DIR/BetterGI.Mac"

DOTNET_ROOT_PATH="${DOTNET_ROOT:-$(dirname "$(realpath "$DOTNET_BIN")")}"

cat > "$CONTENTS/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key>
  <string>BetterGI</string>
  <key>CFBundleDisplayName</key>
  <string>BetterGI (PlayCover)</string>
  <key>CFBundleIdentifier</key>
  <string>com.bettergi.macos.playcover</string>
  <key>CFBundleVersion</key>
  <string>0.67.2</string>
  <key>CFBundleShortVersionString</key>
  <string>0.67.2-mac.2</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleExecutable</key>
  <string>BetterGI.Mac</string>
  <key>NSHighResolutionCapable</key>
  <true/>
  <key>LSEnvironment</key>
  <dict>
    <key>DOTNET_ROOT</key>
    <string>${DOTNET_ROOT_PATH}</string>
  </dict>
  <key>NSRemovableVolumesUsageDescription</key>
  <string>当原神或一条龙执行器位于外置盘时，BetterGI 需要读取安装文件并运行任务。</string>
  <key>NSScreenCaptureUsageDescription</key>
  <string>BetterGI 需要录屏权限，通过 ScreenCaptureKit 捕获 PlayCover 原神游戏画面以进行图像识别。</string>
  <key>NSAppleEventsUsageDescription</key>
  <string>BetterGI 需要辅助功能权限，以向 PlayCover 原神键鼠插件发送按键与鼠标事件。</string>
</dict>
</plist>
EOF

if [[ -f "$DEST/Contents/Resources/AppIcon.icns" ]]; then
  cp "$DEST/Contents/Resources/AppIcon.icns" "$RES_DIR/AppIcon.icns"
  plutil -insert CFBundleIconFile -string AppIcon.icns "$CONTENTS/Info.plist"
fi
python3 "$ROOT_DIR/Build/Scripts/mac_bundle.py" sign "$APP_DIR"
python3 "$ROOT_DIR/Build/Scripts/mac_bundle.py" install "$APP_DIR" "$DEST"
echo "Done! App bundle ready at: $DEST"
