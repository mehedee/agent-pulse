#!/bin/bash
# Builds out/AgentPulse.app; `Mac/build.sh dmg` also packs out/AgentPulse-<version>.dmg.
# Set SIGN_IDENTITY to a Developer ID to sign for release; without it the build is signed ad hoc for this Mac.
set -euo pipefail
cd "$(dirname "$0")/.."
version=0.7.2
dst=out/AgentPulse.app/Contents
mkdir -p "$dst/MacOS" "$dst/Resources"
cat > "$dst/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>AgentPulse</string>
<key>CFBundleName</key><string>AgentPulse</string>
<key>CFBundleIdentifier</key><string>local.agentpulse.monitor</string>
<key>CFBundleShortVersionString</key><string>$version</string>
<key>CFBundleVersion</key><string>$version</string>
<key>CFBundleIconFile</key><string>AppIcon</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>LSMinimumSystemVersion</key><string>13.0</string>
<key>LSUIElement</key><true/>
</dict></plist>
PLIST
for name in codex claude; do
  path="$(tr -d '\r\n' < "Assets/$name.path")"
  box='0 0 24 24'
  if [[ "$name" == codex ]]; then path="${path#F0 }"; box='2.5 2.5 19 19'; fi
  printf '<svg xmlns="http://www.w3.org/2000/svg" viewBox="%s" width="48" height="48"><path fill="white" fill-rule="evenodd" d="%s"/></svg>' "$box" "$path" > "$dst/Resources/$name.svg"
done
cp Assets/provider-logos.html Assets/Lobe-LICENSE.txt "$dst/Resources/"
icons=out/AppIcon.iconset
rm -rf "$icons" && mkdir -p "$icons"
for s in 16 32 128 256 512; do
  sips -z $s $s Assets/AppIcon-1024.png --out "$icons/icon_${s}x${s}.png" >/dev/null
  sips -z $((s*2)) $((s*2)) Assets/AppIcon-1024.png --out "$icons/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$icons" -o "$dst/Resources/AppIcon.icns"
xcrun swiftc -target "$(uname -m)-apple-macos13.0" -swift-version 5 -O Mac/*.swift -o "$dst/MacOS/AgentPulse"
sign=(--force --sign "${SIGN_IDENTITY:--}")
[[ -n "${SIGN_IDENTITY:-}" ]] && sign+=(--options runtime --timestamp)
codesign "${sign[@]}" out/AgentPulse.app
if [[ "${1:-}" == dmg ]]; then
  stage=out/dmg && rm -rf "$stage" && mkdir -p "$stage"
  ditto out/AgentPulse.app "$stage/AgentPulse.app"
  ln -s /Applications "$stage/Applications"
  rm -f "out/AgentPulse-$version.dmg"
  hdiutil create -volname AgentPulse -srcfolder "$stage" -ov -format UDZO "out/AgentPulse-$version.dmg" >/dev/null
  [[ -n "${SIGN_IDENTITY:-}" ]] && codesign --force --timestamp --sign "$SIGN_IDENTITY" "out/AgentPulse-$version.dmg"
  echo "out/AgentPulse-$version.dmg"
fi
