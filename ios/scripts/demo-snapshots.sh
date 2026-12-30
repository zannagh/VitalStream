#!/usr/bin/env bash
# Renders the demo mode and the server choice to PNG on a simulator that runs without a window (simctl only; Simulator.app
# is never opened). A small snapshot app (scripts/demo-snapshots/) is built from the app's own views, on in-memory data:
# no pairing, Keychain, Health or network is touched, and the shipped app is not changed.
#
#   ios/scripts/demo-snapshots.sh build            builds the snapshot app (run it under `ct lock build`)
#   ios/scripts/demo-snapshots.sh shoot <repo root>  makes the devices, takes the shots, deletes the devices again
#   ios/scripts/demo-snapshots.sh shoot-store <repo root>  renders the dark iPhone 17 Pro store set only
#   ios/scripts/demo-snapshots.sh shoot-recovery <folder>  renders the screens of a recovery that is left or set aside
#
# Devices it makes are named demo-snap-* and deleted at the end, also when a step fails.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
ios="$(cd "$here/.." && pwd)"
products="$ios/build/DerivedData/Build/Products/Debug-iphonesimulator"
app="$ios/build/demo-snapshots/DemoSnapshots.app"
bundle_id="org.example.demo-snapshots"

# The first screen's server section and entry view are copied with the one change the shots need: the section starts
# with an own host typed in, and the entry view takes its server choice from the snapshot app, not the app's services.
patch_sources() {
  local out="$1"
  mkdir -p "$out"
  sed -e 's/struct ServerChoiceSection/struct TypedServerChoiceSection/' \
      -e 's/@State private var isTyping = false/@State private var isTyping = true/' \
      -e 's/@State private var address = ""/@State private var address = "health.example.org"/' \
      "$ios/VitalStream/Pairing/ServerChoiceSection.swift" > "$out/TypedServerChoiceSection.swift"
  sed -e 's/struct ServerEntryView/struct SnapshotEntryView/' \
      -e 's/AppServices.shared.serverChoice/SnapshotEntry.choice/' \
      -e 's/ServerChoiceSection(choice: choice)/SnapshotChoiceSection(choice: choice)/' \
      -e 's/^        Form {$/        ScrollViewReader { proxy in Form {/' \
      -e 's/action: onDemo)$/action: onDemo).id("sample")/' \
      -e 's/^        .sheet(isPresented: \$showsScanner) {$/        .onAppear { if SnapshotEntry.bottom { DispatchQueue.main.asyncAfter(deadline: .now() + 1) { proxy.scrollTo("sample", anchor: .bottom) } } }\n        }\n        .sheet(isPresented: $showsScanner) {/' \
      "$ios/VitalStream/Pairing/ServerEntryView.swift" > "$out/SnapshotEntryView.swift"
  # The recovery screen asks a server; the copy shows the answer the snapshot app names instead.
  sed -e 's/struct RecoveryView/struct SnapshotRecoveryView/' \
      -e 's/\.task { await look() }/.task { stage = SnapshotRecovery.look }/' \
      -e 's/private var prepared: PhoneRecoveryPrepared?/private var prepared = SnapshotRecovery.prepared/' \
      -e 's/if scenePhase == \.active, let stage/if false, let stage/' \
      "$ios/VitalStream/Recovery/RecoveryView.swift" > "$out/SnapshotRecoveryView.swift"
  grep -q 'stage = SnapshotRecovery.look' "$out/SnapshotRecoveryView.swift"
  grep -q 'if false, let stage' "$out/SnapshotRecoveryView.swift"
  grep -q 'prepared = SnapshotRecovery.prepared' "$out/SnapshotRecoveryView.swift"
  grep -q 'isTyping = true' "$out/TypedServerChoiceSection.swift"
  grep -q 'health.example.org' "$out/TypedServerChoiceSection.swift"
  grep -q 'SnapshotEntry.choice' "$out/SnapshotEntryView.swift"
  grep -q 'SnapshotChoiceSection' "$out/SnapshotEntryView.swift"
  grep -q 'proxy.scrollTo' "$out/SnapshotEntryView.swift"
  grep -q '.id("sample")' "$out/SnapshotEntryView.swift"
}

build() {
  "$here/build.sh" > /dev/null
  mkdir -p "$ios/build/demo-snapshots/patched" "$app"
  patch_sources "$ios/build/demo-snapshots/patched"
  local sources=()
  while IFS= read -r file; do
    sources+=("$file")
  done < <(find "$ios/VitalStream" -name '*.swift' ! -name VitalStreamApp.swift | sort)
  xcrun swiftc -parse-as-library -swift-version 6 -Onone -module-name DemoSnapshots \
    -target arm64-apple-ios17.0-simulator -sdk "$(xcrun --sdk iphonesimulator --show-sdk-path)" \
    -I "$products" -o "$app/DemoSnapshots" \
    "$here"/demo-snapshots/*.swift "$ios"/build/demo-snapshots/patched/*.swift "${sources[@]}" "$products/VitalStreamKit.o"
  mkdir -p "$app/VitalStreamKit_VitalStreamKit.bundle"
  cp -R "$products/VitalStreamKit_VitalStreamKit.bundle/." "$app/VitalStreamKit_VitalStreamKit.bundle/"
  cat > "$app/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleIdentifier</key><string>$bundle_id</string>
  <key>CFBundleExecutable</key><string>DemoSnapshots</string>
  <key>CFBundleName</key><string>VitalStream</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>0.1.0</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>VSDefaultServer</key><string></string>
  <key>UILaunchScreen</key><dict/>
  <key>UIRequiredDeviceCapabilities</key><array><string>arm64</string></array>
</dict></plist>
EOF
  codesign -s - -f "$app" > /dev/null
  echo "Snapshot app built: $app"
}

udid=""
cleanup() {
  if [[ -n "$udid" ]]; then
    xcrun simctl shutdown "$udid" 2> /dev/null || true
    xcrun simctl delete "$udid" 2> /dev/null || true
    echo "Deleted simulator $udid"
  fi
}

# device <label> <device type> <output directory> <appearances> <screens...>
device() {
  local label="$1" type="$2" out="$3" appearances="$4"
  shift 4
  local runtime
  runtime="$(xcrun simctl list runtimes available | sed -n 's/.*\(com\.apple\.CoreSimulator\.SimRuntime\.iOS-[0-9-]*\).*/\1/p' | tail -1)"
  udid="$(xcrun simctl create "demo-snap-$label" "$type" "$runtime")"
  echo "Created simulator demo-snap-$label ($udid)"
  xcrun simctl boot "$udid"
  xcrun simctl bootstatus "$udid" > /dev/null
  xcrun simctl status_bar "$udid" override --time 9:41 --batteryState charged --batteryLevel 100 \
    --cellularMode active --cellularBars 4 --wifiBars 3
  xcrun simctl install "$udid" "$app"
  mkdir -p "$out"
  local appearance screen delay=4
  if [[ "$label" == store ]]; then
    delay=8
  fi
  for appearance in $appearances; do
    xcrun simctl ui "$udid" appearance "$appearance"
    for screen in "$@"; do
      xcrun simctl terminate "$udid" "$bundle_id" 2> /dev/null || true
      xcrun simctl launch "$udid" "$bundle_id" -screen "$screen" > /dev/null
      sleep "$delay"
      xcrun simctl io "$udid" screenshot --type=png "$out/${screen#store-}-$appearance.png" 2> /dev/null
    done
  done
  cleanup
  udid=""
}

shoot() {
  local root="$1"
  trap cleanup EXIT
  device six-nine "iPhone 17 Pro Max" "$root/docs/screenshots/app-store/1320x2868" "light" \
    entry-own demo-overview demo-diagnostics demo-settings demo-kit
  device six-five "iPhone 14 Plus" "$root/docs/screenshots/app-store/1284x2778" "light" \
    entry-own demo-overview demo-diagnostics demo-settings demo-kit
  device demo "iPhone 17 Pro" "$root/docs/screenshots/demo" "light dark" \
    entry-default entry-bottom entry-typing entry-own demo-overview demo-diagnostics demo-settings demo-kit
  # sRGB, no alpha channel (App Store Connect refuses transparency).
  swift "$here/demo-snapshots-flatten.swift" "$root"/docs/screenshots/demo/*.png "$root"/docs/screenshots/app-store/*/*.png
}

shoot_store() {
  local out="$1/docs/screenshots/app-store/dark-1206x2622"
  trap cleanup EXIT
  device store "iPhone 17 Pro" "$out" "dark" store-settings store-overview store-diagnostics store-kit
  swift "$here/demo-snapshots-flatten.swift" "$out"/*.png
}

shoot_recovery() {
  trap cleanup EXIT
  device recovery "iPhone 17 Pro" "$1" "light dark" \
    recovery-offline recovery-no-answer recovery-server-error recovery-unknown recovery-this-phone \
    recovery-sent-no-answer recovery-restarted-no-answer \
    recovery-leave recovery-set-aside \
    recovery-start recovery-start-keys recovery-over-keys recovery-delete recovery-settings recovery-handover
}

case "${1:-}" in
  build) build ;;
  shoot) shoot "${2:?usage: demo-snapshots.sh shoot <repo root>}" ;;
  shoot-store) shoot_store "${2:?usage: demo-snapshots.sh shoot-store <repo root>}" ;;
  shoot-recovery) shoot_recovery "${2:?usage: demo-snapshots.sh shoot-recovery <folder>}" ;;
  *) echo "usage: $0 build | shoot <repo root> | shoot-store <repo root> | shoot-recovery <folder>" >&2; exit 64 ;;
esac
