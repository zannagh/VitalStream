#!/usr/bin/env bash
# Compile check of the app without signing. Usage: scripts/build.sh [simulator|device|all] (default: simulator)
set -euo pipefail
cd "$(dirname "$0")/.."

what="${1:-simulator}"

# A self-hosted runner runs each job in its own sandbox, which refuses SwiftPM's nested one for package manifests. There
# only, that sandbox is turned off (Xcode's own setting; the packages use no plugins, so there is no plugin sandbox to
# turn off); locally and on hosted runners it stays on.
sandbox=()
if [[ "${RUNNER_ENVIRONMENT:-}" == "self-hosted" ]]; then
  sandbox=(-IDEPackageSupportDisableManifestSandbox=YES)
fi

build() {
  xcodebuild build -quiet \
    -project VitalStream.xcodeproj -scheme VitalStream \
    -destination "$1" -derivedDataPath build/DerivedData \
    ${sandbox[@]+"${sandbox[@]}"} CODE_SIGNING_ALLOWED=NO
}

case "$what" in
  simulator) build 'generic/platform=iOS Simulator' ;;
  device) build 'generic/platform=iOS' ;;
  all) build 'generic/platform=iOS Simulator'; build 'generic/platform=iOS' ;;
  *) echo "usage: $0 [simulator|device|all]" >&2; exit 64 ;;
esac
echo "Build succeeded ($what)."
