#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p build
echo 'Compiling core checks'
xcrun swiftc -swift-version 5 Sources/Core.swift Tests/main.swift -o build/core-tests
echo 'Running core checks'
build/core-tests
echo 'Running native UI checks'
python3 scripts/run-smoke.py build/PCNemu-kun.app/Contents/MacOS/PCNemu-kun "$PWD/build/smoke"
test "$(find build/smoke -name '*.png' | wc -l | tr -d ' ')" = 9
