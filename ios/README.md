# VitalStream for iOS

The iPhone app syncs HealthKit to the owner's own VitalStream server, end-to-end encrypted with suite VS1. This folder
holds two things:

- `VitalStreamKit/`: a Swift package with everything that does not need a screen: suite VS1 (crypto) now, sync and the
  write queue later. CryptoKit only, no third-party code. It builds for iOS 17 and macOS 14, so its tests run on a Mac
  without a simulator.
- `VitalStream.xcodeproj` with `VitalStream/`: the SwiftUI app (bundle id `me.zannagh.vitalstream`, iOS 17+), which
  links the kit. For now it is a shell: one screen, no HealthKit calls.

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
current step uses (HealthKit for now).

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

## Adapted from our existing iOS app

The project layout (a hand-written project with synchronized folders), its build settings, the shared scheme, the
`Info.plist` and entitlements structure, the privacy manifest, the build script, and the networking pieces in the kit
(`APIClient`, `SameOriginRedirects`, the authorizers, `ServerURL`, the test URL stub) are adapted from our existing iOS
app, renamed and trimmed to what VitalStream needs. So are the Keychain store with its add-then-swap replacement, the
credential store protocol and its in-memory test double, the device description, base64url, the pairing state machine
(from its sign-in state machine, with device linking replaced by pairing), and the Sign in with Apple error handling.

## What later steps add

- **I2 pairing:** server URL and QR pairing, first-pairing confirmation of host and identity-key fingerprint, passphrase
  pairing after a passkey login, pins and the device key in the Keychain, the two-phase device secret, device auth for a
  URL change, and the Apple login path (an Apple ID only signs in to an account it was linked to).
- **I3 HealthKit sync:** the pinned fingerprints are only stored so far, not yet checked against a signed manifest; the
  first sync must verify the first manifest against them before any upload. Also anchored queries per type, batches per
  group, upload, manifest verification at every sync with
  the key-change stop and local confirmation.
- **I4 write queue:** expiry, replay, payload-field and tier checks on top of `WriteItemSignature`, on-device
  confirmation, local notifications, polling.
- **I5 settings:** notices, reset and deletion cancel, in-app deletion, demo mode with synthetic data.
