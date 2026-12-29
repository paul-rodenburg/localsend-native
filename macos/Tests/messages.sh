#!/bin/bash
# Checks that the app understands every message in bridge/messages.json, and uses every command. Build the app first.
set -euo pipefail
cd "$(dirname "$0")/.."
program="$(mktemp -d)/messages"
trap 'rm -rf "$(dirname "$program")"' EXIT
arch="$(uname -m)"
xcrun swiftc -swift-version 6 -default-isolation MainActor -target "$arch-apple-macos26.0" -module-cache-path .build/ModuleCache \
    -I ../bridge/include Sources/Engine.swift Tests/messages/main.swift "../target/${arch/arm64/aarch64}-apple-darwin/release/liblocalsend_bridge.a" \
    -framework SystemConfiguration -framework Security -o "$program"
"$program" ../bridge/messages.json Sources/Engine.swift
