#!/usr/bin/env bash
# Builds Lumen.app (a real macOS bundle: Dock name, icon, Cmd-Tab label) into ./dist.
# usage: tools/package-macos.sh [osx-arm64|osx-x64]   (default: this machine's architecture)
set -euo pipefail
cd "$(dirname "$0")/.."
NAME="Lumen"
RID="${1:-$([ "$(uname -m)" = arm64 ] && echo osx-arm64 || echo osx-x64)}"
OUT="dist/$NAME.app"
rm -rf "$OUT" dist/publish
dotnet publish MyConsole/MyConsole.csproj -c Release -r "$RID" --self-contained true -o dist/publish
mkdir -p "$OUT/Contents/MacOS" "$OUT/Contents/Resources"
cp -R dist/publish/. "$OUT/Contents/MacOS/"
cp MyConsole/Assets/icon.icns "$OUT/Contents/Resources/icon.icns"
cat > "$OUT/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>$NAME</string>
  <key>CFBundleDisplayName</key><string>$NAME</string>
  <key>CFBundleIdentifier</key><string>dev.lumen.terminal</string>
  <key>CFBundleExecutable</key><string>MyConsole</string>
  <key>CFBundleIconFile</key><string>icon</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>0.1.0</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSHumanReadableCopyright</key><string>$NAME</string>
</dict></plist>
PLIST
chmod +x "$OUT/Contents/MacOS/MyConsole"
echo "Built $OUT. Drag it to Applications, or: open $OUT"
