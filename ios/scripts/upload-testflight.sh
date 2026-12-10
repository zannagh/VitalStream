#!/usr/bin/env bash
# Signs the archive for the App Store and uploads it to App Store Connect (TestFlight).
# Needs, in the environment:
#   ASC_KEY_ID      App Store Connect API key id
#   ASC_ISSUER_ID   issuer id of that key
#   ASC_KEY_PATH    absolute path of the key's .p8 file (only handed to xcodebuild, never read here)
#   ASC_TEAM_ID     Apple Developer team id; ExportOptions.plist holds only the placeholder TEAMID
# Optional:
#   ASC_PROFILE_NAME  App Store profile name, if not the one in ExportOptions.plist
set -euo pipefail
cd "$(dirname "$0")/.."

for name in ASC_TEAM_ID ASC_KEY_ID ASC_ISSUER_ID ASC_KEY_PATH; do
  if [[ -z "${!name:-}" ]]; then
    echo "error: $name is not set (see README, Release)" >&2
    exit 64
  fi
done
if [[ "$ASC_KEY_PATH" != /* || ! -f "$ASC_KEY_PATH" ]]; then
  echo "error: ASC_KEY_PATH must be the absolute path of an existing key file" >&2
  exit 66
fi

archive=build/VitalStream.xcarchive
if [[ ! -d "$archive" ]]; then
  echo "error: $archive is missing, run scripts/archive.sh first" >&2
  exit 66
fi

mkdir -p build/export
options=build/export/ExportOptions.plist
cp ExportOptions.plist "$options"
plutil -replace teamID -string "$ASC_TEAM_ID" "$options"
if [[ "$(plutil -extract teamID raw "$options")" == "TEAMID" ]]; then
  echo "error: ASC_TEAM_ID still names the placeholder TEAMID" >&2
  exit 64
fi
if [[ -n "${ASC_PROFILE_NAME:-}" ]]; then
  # Dots in the bundle id are part of the key, so they are escaped for plutil.
  plutil -replace 'provisioningProfiles.me\.zannagh\.vitalstream' \
    -string "$ASC_PROFILE_NAME" "$options"
fi

xcodebuild -exportArchive \
  -archivePath "$archive" \
  -exportOptionsPlist "$options" \
  -exportPath build/export \
  -authenticationKeyID "$ASC_KEY_ID" \
  -authenticationKeyIssuerID "$ASC_ISSUER_ID" \
  -authenticationKeyPath "$ASC_KEY_PATH"

echo "Uploaded. App Store Connect processes the build before it shows up in TestFlight."
