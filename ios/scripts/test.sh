#!/usr/bin/env bash
# Unit tests of VitalStreamKit on the Mac itself: no simulator, no Keychain, no signing.
set -euo pipefail
cd "$(dirname "$0")/../VitalStreamKit"

# A self-hosted runner runs each job in its own sandbox, which refuses SwiftPM's nested one (sandbox-exec: Operation not
# permitted). There only, SwiftPM's sandbox is turned off; locally and on hosted runners it stays on.
sandbox=()
if [[ "${RUNNER_ENVIRONMENT:-}" == "self-hosted" ]]; then
  sandbox=(--disable-sandbox)
fi

swift test ${sandbox[@]+"${sandbox[@]}"} "$@"
