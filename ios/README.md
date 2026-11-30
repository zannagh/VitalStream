# VitalStream for iOS

The iPhone app syncs HealthKit to the owner's own VitalStream server, end-to-end encrypted with suite VS1. This folder
starts with `VitalStreamKit/`: a Swift package with everything that does not need a screen: suite VS1 (crypto) now,
sync and the write queue later. CryptoKit only, no third-party code. It builds for iOS 17 and macOS 14, so its tests
run on a Mac without a simulator. The app project follows in the next change.

## Build and test

Needs Xcode 27 (CI uses 27.2). No other tools.

```sh
ios/scripts/test.sh                 # swift test of VitalStreamKit on the Mac
```

It neither boots a simulator nor touches the Keychain. CI (`.github/workflows/ios.yml`) runs it on the `xcode-27`
runner, only when `ios/`, `test/vectors/`, the server's type-group map or the workflow change.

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

The phone holds no root key, so it never opens wraps. CryptoKit has neither Argon2id nor XChaCha20-Poly1305, so the
kit reproduces each wrap's key-encryption key and AAD byte for byte instead of opening it, and the two `must_fail`
cases that need those primitives (wrong passphrase, flipped ciphertext) are counted by the tests rather than run.
