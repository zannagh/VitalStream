#!/usr/bin/env bash
# Makes the release archive, build/VitalStream.xcarchive, without a signing identity: the App Store signature is added
# when scripts/upload-testflight.sh exports it.
#   BUILD_NUMBER=17 scripts/archive.sh     (BUILD_NUMBER is optional and replaces CURRENT_PROJECT_VERSION)
set -euo pipefail
cd "$(dirname "$0")/.."

archive=build/VitalStream.xcarchive
app="$archive/Products/Applications/VitalStream.app"
required_entitlements=(
  com.apple.developer.healthkit.background-delivery
  com.apple.developer.applesignin
)

# An earlier archive is kept, with its dSYMs, under the time it was moved aside.
if [[ -e "$archive" ]]; then
  mv "$archive" "build/VitalStream-$(date +%Y%m%d-%H%M%S).xcarchive"
fi

overrides=(CODE_SIGNING_ALLOWED=NO)
if [[ -n "${BUILD_NUMBER:-}" ]]; then
  overrides+=("CURRENT_PROJECT_VERSION=$BUILD_NUMBER")
fi

xcodebuild archive -quiet \
  -project VitalStream.xcodeproj \
  -scheme VitalStream \
  -destination 'generic/platform=iOS' \
  -derivedDataPath build/DerivedData \
  -archivePath "$archive" \
  "${overrides[@]}"

# Without a signature the app has no entitlements, and the export keeps only those the app already carries. An ad-hoc
# signature (no certificate, nothing from the Keychain) records them; then each one needed is checked.
codesign --force --sign - --entitlements VitalStream.entitlements --generate-entitlement-der "$app"
signed="$(codesign -d --entitlements - "$app" 2>/dev/null)"
for entitlement in "${required_entitlements[@]}"; do
  if ! grep -qF "$entitlement" <<<"$signed"; then
    echo "error: the archived app lacks the entitlement $entitlement" >&2
    exit 1
  fi
done

echo "Archived to $archive"
