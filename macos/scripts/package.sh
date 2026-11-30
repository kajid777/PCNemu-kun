#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p build/distribution build/dmg-root
ditto build/PCNemu-kun.app build/dmg-root/PCNemu-kun.app
ln -sfn /Applications build/dmg-root/Applications
cp INSTALL.txt build/dmg-root/INSTALL.txt
hdiutil create -volname 'PCNemu-kun' -srcfolder build/dmg-root -ov -format UDZO build/distribution/PCNemu-kun_macOS_universal.dmg
ditto -c -k --sequesterRsrc --keepParent build/PCNemu-kun.app build/distribution/PCNemu-kun_macOS_universal.zip
# Verify the actual compressed and mounted distributions.
mkdir -p build/zip-check
ditto -x -k build/distribution/PCNemu-kun_macOS_universal.zip build/zip-check
codesign --verify --deep --strict build/zip-check/PCNemu-kun.app
python3 scripts/run-smoke.py build/zip-check/PCNemu-kun.app/Contents/MacOS/PCNemu-kun "$PWD/build/distribution-smoke"
hdiutil verify build/distribution/PCNemu-kun_macOS_universal.dmg
mkdir -p build/dmg-check
hdiutil attach -nobrowse -readonly -mountpoint "$PWD/build/dmg-check" build/distribution/PCNemu-kun_macOS_universal.dmg
trap 'hdiutil detach "$PWD/build/dmg-check"' EXIT
codesign --verify --deep --strict build/dmg-check/PCNemu-kun.app
python3 scripts/run-smoke.py build/dmg-check/PCNemu-kun.app/Contents/MacOS/PCNemu-kun "$PWD/build/dmg-smoke"
test -L build/dmg-check/Applications
(cd build/distribution && shasum -a 256 ./*.dmg ./*.zip > SHA256SUMS.txt)
