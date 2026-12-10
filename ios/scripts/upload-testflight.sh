#!/usr/bin/env bash
# Exports build/VitalStream.xcarchive signed for the App Store and uploads it to App Store Connect, for TestFlight.
#
# Required in the environment:
#   ASC_TEAM_ID     your Apple Developer team id (ExportOptions.plist only holds the placeholder TEAMID)
#   ASC_KEY_ID      the App Store Connect API key's id
#   ASC_ISSUER_ID   the issuer id of that key
#   ASC_KEY_PATH    absolute path of the key's .p8 file; it is handed to xcodebuild and never read here
# Optional:
#   ASC_PROFILE_NAME  the App Store provisioning profile, when not the one ExportOptions.plist names
set -euo pipefail
cd "$(dirname "$0")/.."

archive=build/VitalStream.xcarchive
export_dir=build/export
options="$export_dir/ExportOptions.plist"

fail() {
  echo "error: $2" >&2
  exit "$1"
}

for variable in ASC_TEAM_ID ASC_KEY_ID ASC_ISSUER_ID ASC_KEY_PATH; do
  [[ -n "${!variable:-}" ]] || fail 64 "$variable is not set (see README, TestFlight)"
done
[[ "$ASC_KEY_PATH" == /* && -f "$ASC_KEY_PATH" ]] || fail 66 "ASC_KEY_PATH must be the absolute path of an existing key file"
[[ -d "$archive" ]] || fail 66 "$archive is missing: run scripts/archive.sh first"

# The team id goes into a copy under build/, so the real one is never written to a tracked file.
mkdir -p "$export_dir"
cp ExportOptions.plist "$options"
plutil -replace teamID -string "$ASC_TEAM_ID" "$options"
[[ "$(plutil -extract teamID raw "$options")" != "TEAMID" ]] || fail 64 "ASC_TEAM_ID is still the placeholder TEAMID"
if [[ -n "${ASC_PROFILE_NAME:-}" ]]; then
  # The bundle id's dots are part of the key name, so plutil needs them escaped.
  plutil -replace 'provisioningProfiles.me\.zannagh\.vitalstream' -string "$ASC_PROFILE_NAME" "$options"
fi

xcodebuild -exportArchive \
  -archivePath "$archive" \
  -exportOptionsPlist "$options" \
  -exportPath "$export_dir" \
  -authenticationKeyID "$ASC_KEY_ID" \
  -authenticationKeyIssuerID "$ASC_ISSUER_ID" \
  -authenticationKeyPath "$ASC_KEY_PATH"

echo "Uploaded. App Store Connect processes the build before it shows up in TestFlight."
