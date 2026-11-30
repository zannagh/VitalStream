# VitalStream for iOS

The iPhone app syncs HealthKit to the owner's own VitalStream server, end-to-end encrypted with suite VS1. This folder
holds two things:

- `VitalStreamKit/`: a Swift package with everything that does not need a screen: suite VS1 (crypto) and sync now, the
  write queue later. CryptoKit only, no third-party code. It builds for iOS 17 and macOS 14, so its tests run on a Mac
  without a simulator.
- `VitalStream.xcodeproj` with `VitalStream/`: the SwiftUI app (bundle id `me.zannagh.vitalstream`, iOS 17+), which
  links the kit. It pairs with a server (the screens, the camera scanner and the system adapters for the Keychain,
  Sign in with Apple, passkeys and Face ID), reads HealthKit and uploads. It does not write to HealthKit yet.

## Build and test

Needs Xcode 27 (CI uses 27.2). No other tools: no Homebrew, XcodeGen or Tuist.

```sh
ios/scripts/test.sh                 # swift test of VitalStreamKit on the Mac
ios/scripts/build.sh                # app for a generic iOS Simulator, unsigned
ios/scripts/build.sh device         # app for a generic iOS device, unsigned
```

Both build without signing (`CODE_SIGNING_ALLOWED=NO`) and neither boots a simulator, opens Xcode or touches the
Keychain. To run on a phone, put `DEVELOPMENT_TEAM` and `CODE_SIGN_STYLE = Automatic` in
`ios/Signing.local.xcconfig` (ignored by git); `VitalStream.xcconfig` includes it when present. The App ID already
has HealthKit (with background delivery), Sign in with Apple and push; the app's entitlements turn on only what the
current step uses (HealthKit with background delivery, and Sign in with Apple).

CI (`.github/workflows/ios.yml`) runs both on the `xcode-27` runner, only when `ios/`, `test/vectors/`, the server's
type-group map, its word list or the workflow change.

## What is in the kit

Each part mirrors the server's `src/VitalStream.Crypto` and is checked against the shared vectors in `test/vectors`,
which the tests read from the repository (never copied).

| Part | What it does | Vectors |
| --- | --- | --- |
| `Encoding` | `canon(…)` writer and reader, UUID byte order, constant-time compare | `vs1/canon.json` |
| `Keys` | Ed25519 and X25519 key rules (canonical, not small order), Ed25519 verify with canonical `s`, fingerprints | `vs1/manifest.json` |
| `HPKE` | RFC 9180 base mode, X25519 / HKDF-SHA256 / ChaCha20-Poly1305, on CryptoKit's HPKE | `rfc9180/…base.json` |
| `DataKeys` | Data keys sealed to a group key, the commitment tag | `vs1/data-key.json` |
| `Payload` | Sample AAD, 64-byte-bucket padding, sealing and opening sample payloads | `vs1/sample-payload.json` |
| `TypeGroups` | HealthKit type to key group; a byte-for-byte copy of the server's map, a test fails on drift | – |
| `Writes` | Write-item message, payload hash and signature check (the policy comes with the write queue) | `vs1/write-item.json` |
| `Devices` | Opening payloads sealed to this device's key | `vs1/wraps.json` (device seal) |
| `Manifest` | Parsing, signature and cross-signature checks, pin rules (rotation, for-cause, rollback) | `vs1/manifest.json` |
| `Wraps` | Wrap AAD, root-seal AAD, KEK and verifier derivations, KDF floor, recovery-code parsing | `vs1/wraps.json` |
| `Networking` | Server URL parsing, a JSON client with same-origin redirects and Bearer credentials | – |
| `Pairing` | Pairing offers (QR JSON), server addresses, fingerprint words, the pairing state machine | `vs1/fingerprint-words.json` |
| `Auth` | The short sign-in for passphrase pairing (passkey or Apple), then unlock and pairing code | – |
| `Credentials` | The Keychain store (this device only, after first unlock), device secrets, the pairing record | – |
| `Devices` | Also enrollment and the device session with two-phase secret rotation | – |

The phone holds no root key, so it never opens wraps. CryptoKit has neither Argon2id nor XChaCha20-Poly1305, so the
kit reproduces each wrap's key-encryption key and AAD byte for byte instead of opening it, and the two `must_fail`
cases that need those primitives (wrong passphrase, flipped ciphertext) are counted by the tests rather than run.

## Pairing

A phone enrolls only with a single-use pairing code, from the web page's QR code or after signing in and entering the
passphrase on the phone (sent to the same unlock endpoint as the web; signing in alone enrolls and creates nothing).
Before anything is enrolled the person sees the host, the full URL and the identity key fingerprint as words and is
asked "Is this your server?". First pairing is trust on first use. The identity and queue-signing fingerprints are
pinned. A server must be a bare HTTPS origin with an ASCII host (type non-ASCII names in punycode).

**Fingerprint words:** word `i` of eight is number `UInt32(big-endian bytes 4i..<4i+4) mod 7776` of the 32-byte
fingerprint in the EFF large wordlist (CC BY 3.0 US), the copy the server embeds. The web page shows the same words
next to the QR code (shared vector `test/vectors/vs1/fingerprint-words.json`).

**Device secret rotation:** the next secret is stored before its hash is sent, and presented only after the server
acknowledged it with a 2xx. The old secret is used again only if the server refused the new one (401, or 429 with
`WWW-Authenticate`), never after a 429 that follows acceptance, so a retired secret is not presented again.

**Passkeys on the phone** need the app to be associated with the server's domain (a `webcredentials` entitlement and
an `apple-app-site-association` file on the server). Neither exists yet.

## Sync (HealthKit to the server only)

Nothing syncs until the owner taps "Allow access to Health and start syncing"; a new pairing has to be turned on again.

- **Manifest gate.** Every sync first fetches the signed key manifest. The first one must match the fingerprints pinned
  at pairing, later ones must follow the pinned identity key (`prev_ik_sig`); the server's freshness statement must be
  signed by the pinned queue-signing key and be at most 5 minutes from the phone's clock. A for-cause rotation waits for
  Face ID or the passcode and "This was me". A broken chain or a rollback stops sync and says why; the way on is to
  unpair and pair again. Nothing is read, sealed or sent before the gate passed.
- **Upload.** Group by group, one anchored query page (500) per type, sealed in batches of one group (at most 500
  samples and 1 MiB, a fresh data key each). Deletions go to `/sync/v1/deletes`. Anchors are saved only after the
  server acknowledged. A retry sends the same bytes; after a restart the same samples are sealed again and the server
  refuses those it holds. On 409 the manifest is fetched again and, if the keys moved on, the page is sealed anew.
- **State.** `Application Support/VitalStream/sync-state.json` holds anchors, the last complete sync and the random
  salt of the source ids (so the server cannot guess source apps). No secrets; excluded from backups. When each type
  last sent something is kept in memory only. Wiping the pairing removes the file and the "syncing is on" setting. The
  manifest pin is in the Keychain.
- **Triggers,** all through one serialized `SyncCoordinator`, so runs never overlap: HealthKit observers with
  background delivery (registered at launch, completion always called), `BGAppRefreshTask` (earliest 15 min, scheduled
  again each run), `BGProcessingTask` (network required; earliest 15 min while history is incomplete, then 12 h), the
  app coming to the foreground, every 5 minutes while it stays open, and "Sync now". iOS decides when background work
  really runs. HealthKit cannot be read while the iPhone is locked, some types are delivered hourly at most, and after
  a force quit nothing runs until the app is opened. A refused read permission is invisible to the app.
- **Not read yet:** blood pressure and food correlations (their parts are read as quantity types), heartbeat series and
  workout routes. `HealthTests` fails when the type-group map and the SDK drift further apart.

**Payload, version 1** (JSON, padded, sealed): `kind` (`quantity`, `category`, `workout`), `value` and `unit` (or
`quantityText` for an unknown unit), `workoutActivityType`, `durationSeconds`, `sourceName`, `sourceBundleId`,
`metadata` (strings). Metadata is dropped from a sample too large with it; a sample still too large is skipped.

**On a device, still to check:** that the system accepts the full read-authorization request, background delivery and
both background tasks (the simulator has neither).

## TestFlight

Not run by CI. Both scripts need Xcode 27; the second needs an App Store Connect API key.

```sh
BUILD_NUMBER=2 ios/scripts/archive.sh      # unsigned archive, then an ad-hoc signature so the entitlements survive
ASC_KEY_ID=… ASC_ISSUER_ID=… ASC_KEY_PATH=/absolute/path/AuthKey.p8 ios/scripts/upload-testflight.sh
```

The upload exports with `ExportOptions.plist` (team `5MAFJY995R`, profile "VitalStream iOS Provisioning", cloud signing
through the key) and sends the build to App Store Connect. The key path is only handed to `xcodebuild`. Check the
exported app's entitlements before relying on a first build (`codesign -d --entitlements -`).

The Info.plist deliberately has no `ITSAppUsesNonExemptEncryption` key: the app does its own end-to-end encryption
(standard algorithms through CryptoKit), and the encryption questions are answered in App Store Connect for each build.

The app icon is `VitalStream/Assets.xcassets/AppIcon.appiconset` (one 1024x1024 PNG); redraw it from the repository
root with `swift ios/scripts/make-icon.swift`.

## Adapted from our existing iOS app

The project layout (a hand-written project with synchronized folders), its build settings, the shared scheme, the
`Info.plist` and entitlements structure, the privacy manifest, the build script, and the networking pieces in the kit
(`APIClient`, `SameOriginRedirects`, the authorizers, `ServerURL`, the test URL stub) are adapted from our existing iOS
app, renamed and trimmed to what VitalStream needs. So are the Keychain store with its add-then-swap replacement, the
credential store protocol and its in-memory test double, the device description, base64url, the pairing state machine
(from its sign-in state machine, with device linking replaced by pairing), and the Sign in with Apple error handling.
In the app: the system Apple authorizer, the Apple button and the server address entry. For sync: the app delegate
(there for background relaunches), the connectivity monitor, the status model with its summary and pill (its upload
queues became batches), the server reachability check (against `/health`) and the two TestFlight scripts.

## What later steps add

- **I4 write queue:** expiry, replay, payload-field and tier checks on top of `WriteItemSignature`, on-device
  confirmation, local notifications, polling.
- **I5 settings:** notices, reset and deletion cancel, in-app deletion, demo mode with synthetic data.
