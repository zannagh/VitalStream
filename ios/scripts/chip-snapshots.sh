#!/bin/sh
# Renders the status chips to PNG with ImageRenderer as a Mac Catalyst binary: no simulator is booted.
# Usage: ios/scripts/chip-snapshots.sh <output directory> <label>
set -eu
cd "$(dirname "$0")/.."
out="$1"; label="$2"
mkdir -p "$out"
sdk="$(xcrun --sdk macosx --show-sdk-path)"
work="$(mktemp -d)"
xcrun swiftc -parse-as-library -o "$work/chip-snapshots" -target arm64-apple-ios17.0-macabi \
  -sdk "$sdk" -Fsystem "$sdk/System/iOSSupport/System/Library/Frameworks" \
  scripts/chip-snapshots/main.swift VitalStream/Style/StatusChip.swift VitalStream/Sync/FreshnessChip.swift
"$work/chip-snapshots" "$out" "$label"
