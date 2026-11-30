#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p build
sdk="$(xcrun --sdk macosx --show-sdk-path)"
sources=(Sources/*.swift)
for arch in arm64 x86_64; do
  xcrun swiftc -swift-version 5 -O -sdk "$sdk" -target "${arch}-apple-macos13.0" \
    -framework AppKit -framework ApplicationServices -framework ServiceManagement \
    "${sources[@]}" -o "build/PCNemu-kun-${arch}"
done
app="build/PCNemu-kun.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
lipo -create build/PCNemu-kun-arm64 build/PCNemu-kun-x86_64 -output "$app/Contents/MacOS/PCNemu-kun"
cp Info.plist "$app/Contents/Info.plist"
if [[ -n "${GITHUB_RUN_NUMBER:-}" ]]; then
  /usr/libexec/PlistBuddy -c "Set :CFBundleVersion $GITHUB_RUN_NUMBER" "$app/Contents/Info.plist"
fi
cp Resources/* "$app/Contents/Resources/"
iconset="build/AppIcon.iconset"
mkdir -p "$iconset"
for size in 16 32 128 256 512; do
  sips -z "$size" "$size" Resources/AppIcon.png --out "$iconset/icon_${size}x${size}.png" >/dev/null
  double=$((size * 2))
  sips -z "$double" "$double" Resources/AppIcon.png --out "$iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$iconset" -o "$app/Contents/Resources/AppIcon.icns"
# Ad-hoc sealing is not Developer ID signing or Apple notarization.
codesign --force --sign - --identifier com.kajid777.pcnemukun "$app"
codesign --verify --deep --strict --verbose=2 "$app"
lipo -verify_arch arm64 x86_64 "$app/Contents/MacOS/PCNemu-kun"
plutil -lint "$app/Contents/Info.plist"
echo "Built macOS 13+ universal app (Apple Silicon + Intel)."
