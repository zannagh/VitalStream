#!/usr/bin/env bash
# Release archive for devices without a signing identity: distribution signing happens during the
# export (scripts/upload-testflight.sh). Output: build/VitalStream.xcarchive
# An optional BUILD_NUMBER overrides CURRENT_PROJECT_VERSION from VitalStream.xcconfig.
set -euo pipefail
cd "$(dirname "$0")/.."

archive=build/VitalStream.xcarchive
if [[ -e "$archive" ]]; then
  # Keep the previous archive (and its dSYMs) under a time-stamped name.
  mv "$archive" "build/VitalStream-$(date +%Y%m%d-%H%M%S).xcarchive"
fi

settings=(CODE_SIGNING_ALLOWED=NO)
if [[ -n "${BUILD_NUMBER:-}" ]]; then
  settings+=("CURRENT_PROJECT_VERSION=$BUILD_NUMBER")
fi

xcodebuild archive -quiet \
  -project VitalStream.xcodeproj -scheme VitalStream \
  -destination 'generic/platform=iOS' -derivedDataPath build/DerivedData \
  -archivePath "$archive" \
  "${settings[@]}"

# An unsigned archive carries no entitlements, and the export only keeps what the app already
# has. An ad-hoc signature (no certificate, no Keychain) records them.
app="$archive/Products/Applications/VitalStream.app"
codesign --force --sign - --entitlements VitalStream.entitlements --generate-entitlement-der "$app"
recorded="$(codesign -d --entitlements - "$app" 2>/dev/null)"
for entitlement in com.apple.developer.healthkit.background-delivery com.apple.developer.applesignin; do
  if ! grep -qF "$entitlement" <<<"$recorded"; then
    echo "error: the entitlement $entitlement is missing from the archived app" >&2
    exit 1
  fi
done

echo "Archived to $archive"
