#!/usr/bin/env bash
# Builds the app without signing, to check that it compiles.
#   scripts/build.sh [simulator|device|all]     (simulator when no argument is given)
set -euo pipefail
cd "$(dirname "$0")/.."

target="${1:-simulator}"
case "$target" in
  simulator) destinations=('generic/platform=iOS Simulator') ;;
  device) destinations=('generic/platform=iOS') ;;
  all) destinations=('generic/platform=iOS Simulator' 'generic/platform=iOS') ;;
  *)
    echo "usage: $0 [simulator|device|all]" >&2
    exit 64
    ;;
esac

# Self-hosted runners put each job in a sandbox of their own, and SwiftPM's sandbox for package manifests cannot run
# inside it. Only there is SwiftPM's sandbox turned off (an Xcode default; the packages have no plugins, so no plugin
# sandbox is involved). Everywhere else it stays on.
extra=()
if [[ "${RUNNER_ENVIRONMENT:-}" == "self-hosted" ]]; then
  extra+=(-IDEPackageSupportDisableManifestSandbox=YES)
fi

for destination in "${destinations[@]}"; do
  xcodebuild build -quiet \
    -project VitalStream.xcodeproj \
    -scheme VitalStream \
    -destination "$destination" \
    -derivedDataPath build/DerivedData \
    ${extra[@]+"${extra[@]}"} \
    CODE_SIGNING_ALLOWED=NO
done

echo "Build succeeded ($target)."
