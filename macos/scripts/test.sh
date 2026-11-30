#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p build
xcrun swiftc -swift-version 5 Sources/Core.swift Tests/main.swift -o build/core-tests
build/core-tests
build/PCNemu-kun.app/Contents/MacOS/PCNemu-kun --smoke-test "$PWD/build/smoke"
test "$(find build/smoke -name '*.png' | wc -l | tr -d ' ')" = 9
