#!/usr/bin/env bash
# Unit tests of VitalStreamKit on the Mac itself: no simulator, no Keychain, no signing.
set -euo pipefail
cd "$(dirname "$0")/../VitalStreamKit"

swift test "$@"
