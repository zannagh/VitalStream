# VitalStream for iOS

For people who build or change the app. To install and connect it, see the
[quickstart](../README.md#2-connect-the-iphone).

The iPhone app syncs HealthKit to the owner's own VitalStream server, end-to-end encrypted with suite VS1. This folder
holds two things:

- `VitalStreamKit/`: a Swift package with everything that does not need a screen: suite VS1 (crypto), sync and the
  checks of the write queue. CryptoKit only, no third-party code. It builds for iOS 17 and macOS 14, so its tests run on
  a Mac without a simulator.
- `VitalStream.xcodeproj` with `VitalStream/`: the SwiftUI app (bundle id `me.zannagh.vitalstream`, iOS 17+), which
  links the kit. It pairs with a server (the screens, the camera scanner and the system adapters for the Keychain,
  Sign in with Apple, passkeys and Face ID), reads HealthKit and uploads. It writes to
  HealthKit only what the [write queue](#write-queue-phone-side) lets through.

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
| `Manifest` | Parsing and structural rules of a manifest, the pin an old pairing stored | `vs1/manifest.json` |
| `Wraps` | Wrap AAD, root-seal AAD, KEK and verifier derivations, KDF floor, recovery-code parsing | `vs1/wraps.json` |
| `Networking` | Server URL parsing, a JSON client with same-origin redirects and Bearer credentials | – |
| `Pairing` | Pairing offers (QR JSON), server addresses, the server choice and `/auth/instance`, fingerprint words, the pairing state machine | `vs1/fingerprint-words.json` |
| `Auth` | Device-owner authentication (Face ID or the passcode) | – |
| `Credentials` | The Keychain store (this device only, after first unlock), device secrets, the pairing record | – |
| `Devices` | Also enrollment and the device session with two-phase secret rotation | – |

The phone holds no root key, so it never opens wraps. CryptoKit has neither Argon2id nor XChaCha20-Poly1305, so the
kit reproduces each wrap's key-encryption key and AAD byte for byte instead of opening it, and the two `must_fail`
cases that need those primitives (wrong passphrase, flipped ciphertext) are counted by the tests rather than run.

## Pairing

A phone enrolls only with a single-use code from a QR code on the server's web page: a setup code for a new account,
or a recovery code (Security, Recover on a new iPhone) for a new iPhone of an account that is set up. A pairing code of
earlier versions is no longer taken; scanning one says where to get a setup or recovery code instead. There is no
pairing by passphrase or by signing in on the phone. Before anything is enrolled the person sees the host and the full
URL (for a setup code also the queue-signing key's fingerprint as words) and is asked "Is this your server?". First pairing is trust on first use. The queue-signing fingerprint is
pinned. A server must be a bare HTTPS origin with an ASCII host (type non-ASCII names in punycode).

**Server choice:** the first screen preselects `https://vitalstream.zannagh.me` (`ServerChoice.defaultText`); a build
names another default with `VS_DEFAULT_SERVER` in `VitalStream.xcconfig`, a host name such as `health.example.org`.
"Use my own server" takes `host`, `host:port` or `https://host:port`, and keeps the address only once
`GET /auth/instance` answers there as a VitalStream server. Release builds use HTTPS only and App Transport Security
keeps its defaults; debug builds also allow `http://localhost`. The choice is a hint: a scanned code names its own
server, which wins after the confirm screen, and that screen says when it is not the chosen one. "Create an account"
asks the chosen server's `/auth/instance`: an invite-only server is explained, with a link to the source, and the
sign-up page (`/signin#signup`) opens in Safari, because passkeys are made on the web; then the app scans the setup
code. An app older than `minApp` is told to update. Settings, "Change server", needs Face ID or the passcode, tells the
old server, archives this account's phone-key slot (never deleted, so the account can still be recovered with its
kit) and deletes the pairing's Keychain items and caches.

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

- **Keys gate.** Every sync first loads this iPhone's own confirmed manifest from its slot (`PhoneSyncKeySource`): its
  listed group keys, key epoch, account and grants are what is sealed and checked. Only the queue-signing key comes from
  the server (`GET /sync/v1/phone-manifest`), and it must be the one pinned at pairing. The account is the one the
  pairing names, or the one an old stored pin names. A phone without a slot for the account stops with "No keys on this
  iPhone"; a key change that waits for the server's confirmation stops the sync until it is confirmed; the server's
  signed "no manifest" for an account this iPhone holds keys for stops it too. Nothing is read, sealed or sent before
  the keys loaded.
- **Upload.** In rounds: each round reads one anchored query page (500) of every type of every group, so no type's
  long history holds the others back. A round goes group by group, starting with the group whose turn it is (saved in
  the state after each group), so a run cut short by the system hands the next group its turn rather than starting
  over with the first. Each type is read in two windows by start date: the last 14 days first (so
  recent data of every type arrives early), then everything before. A round's pages are sealed per group in batches
  (at most 500 samples and 1 MiB, a fresh data key each) and that group's anchors are saved only after the server
  acknowledged them. Deletions go to `/sync/v1/deletes`. A retry sends the same bytes; after a restart the same samples
  are sealed again and the server refuses those it holds (they cost no upload budget). On 409 the keys are loaded
  again and, if they moved on, the page is sealed anew. A 429 with a `Retry-After` above 60 seconds, or a 413,
  pauses uploads until then (at most 36 hours; a day for 413); nothing is read or sent before, and the anchors stay.
  "Sync now" ends the pause.
- **Re-scan.** A state saved by the first version is read again once from the start (its salt stays): that version
  deleted the state, and with it every anchor, whenever the Keychain could not be read for a moment after a round,
  and could have saved anchors while a read permission was missing. The server keeps what it already holds, but counts
  the re-sent samples against the daily budget. The recent window goes at once; the history waits for a network that
  is neither expensive nor in Low Data Mode, or for the iPhone to charge, and resumes where it stopped.
- **State.** `Application Support/VitalStream/sync-state.json` holds the anchors of both windows, the start of the
  recent window, the scan number, a pause the server asked for, the last complete sync and the random salt of the
  source ids (so the server cannot guess source apps). No secrets; excluded from backups. When each type last sent
  something, how many samples of it the server acknowledged and its last error are kept in memory only. Only a pairing
  that is really gone or replaced removes the file; a Keychain that cannot be read stops the sync and keeps it.
- **Diagnostics** (Sync diagnostics, under the sync status): per type the app reads, whether read access was asked
  for, how many samples Health holds with the first and last start (counted on request), how many the server
  acknowledged since the app started, the anchor state (none, partial, caught up, or saved but not checked since the
  app started) and the last error; and, on request, which types the map does not list hold data, among those the app
  may already read (it asks for no access). Read on the phone only; nothing of it is uploaded, and the screen is
  covered while the app is not in the foreground, so the app switcher shows none of it. It also lists types this iOS
  version does not know, and the steps that were unfinished when the app last ended (a crash, or iOS ending it), from
  `Application Support/VitalStream/breadcrumb.json`, which holds step names only. Wiping the pairing removes the file and the "syncing is on" setting. A
  manifest pin that an old pairing stored stays in the Keychain, read only.
- **Triggers,** all through one serialized `SyncCoordinator`, so runs never overlap: HealthKit observers with
  background delivery (registered at launch, completion always called), `BGAppRefreshTask` (earliest 15 min, scheduled
  again each run), `BGProcessingTask` (network required; earliest 15 min while history is incomplete, then 12 h), the
  app coming to the foreground, every 5 minutes while it stays open, and "Sync now". iOS decides when background work
  really runs. HealthKit cannot be read while the iPhone is locked, some types are delivered hourly at most, and after
  a force quit nothing runs until the app is opened. A refused read permission is invisible to the app.
- **Background wakes** (`SyncWakes`). Background delivery is turned on at every launch (asking again is harmless;
  refused types are logged and shown in Sync diagnostics). A HealthKit update, the refresh task and an unlock run a
  short recent-only pass (`SyncScope.recentOnly`: the recent window only, no history, no history re-sync, deferred
  series, write queue or summaries, and it does not count as a complete sync); only the processing task runs a full
  sync. Updates that arrive within a second of each other (one per type at a launch) join one pass, and those that
  arrive while it runs add one more. An update or unlock holds `beginBackgroundTask` while its pass runs; HealthKit gets
  its answer when the pass ends, or at 25 seconds, and a pass still running when the time runs out is cut short. A wake
  that finds the iPhone locked skips the pass, and the next unlock (`protectedDataDidBecomeAvailable`) runs one. The
  last 50 wakes (time, trigger, how many updates, outcome: uploaded N, locked, no network, cut short) are kept in the
  app's settings and shown in Sync diagnostics; no health values.
- **Nothing waits forever.** Every HealthKit read and every request has a limit (`Deadline`, `HealthLimits`,
  `APISession`; an upload's limit grows with its size); at the limit it is stopped and a late answer is ignored. The
  limits count the time the app runs, not the time iOS suspends it. A type whose read times out is left out of that
  sync and its anchor stays; the third one ends the sync, after what was read is sent and the turn went to the next
  group. A series that times out is deferred; when all of a page do, the type is left out of the rest of that sync and
  its history does not count as read. A watchdog
  (`SyncWatchdog`) ends a sync without any progress for 10 minutes and shows in which step. "Sync now" starts over when
  the running sync made no progress for 150 seconds. A run that was given up on can no longer save, send or change what is shown
  (`RunLease`).
  One device request runs at a time, and one that was given up on is off the line before the next starts. A 429 or 503
  with a short `Retry-After` is waited out (about two minutes in all) and never pauses uploads. While the app is open, a
  sync stopped by a pause, a busy or failing server or a missing connection goes on by itself (`resumeDelay`).
  HealthKit's observer gets its answer after 25 seconds at most. The main screen shows the step, what the sync waits
  for, the last complete sync and the last error (kept in the app's settings until a sync completes).
- **Not read yet:** blood pressure and food correlations (their parts are read as quantity types), heartbeat series and
  workout routes. `HealthTests` fails when the type-group map and the SDK drift further apart.

**Payload, version 1** (JSON, padded, sealed): `kind` (`quantity`, `category`, `workout`), `value` and `unit` (or
`quantityText` for an unknown unit), `workoutActivityType`, `durationSeconds`, `sourceName`, `sourceBundleId`,
`metadata` (strings). Metadata is dropped from a sample too large with it, except a menstrual flow's cycle start
(`HKMenstrualCycleStart`, `"1"` or `"0"`; payloads from earlier builds may also say `"true"` or `"false"`, and have
lost it where their metadata was dropped); a sample still too large is skipped.

**On a device, still to check:** that the system accepts the full read-authorization request, background delivery and
both background tasks (the simulator has neither).

## Write queue (phone side)

Items queued by an API credential or the web are fetched inside the one serialized sync (`SyncEngine.run`, after its
uploads; there is no second loop). The phone is the authority. For each item `WriteVerifier` checks, in order: the
queue-signing key's signature over the phone's **own** user and device id; expiry by the phone's clock; the payload,
opened with the device key and matched to the signed write id, operation, type and credential; the phone's own
allow-list (`Resources/vs1-writable-types.json`, a copy of the server's file that a test keeps byte-equal) and tier
table (`WriteTier`; blocked types are never written, a signed tier weaker than the local one is refused, restricted
types need `every`); then value, unit, span and start time. `WriteLedger` remembers outcomes (replay), confirmed
(credential, type) pairs (first use) and applied write ids (delete targets). Every confirmation (restricted, `every`, first use of a credential, type and operation, or an item over 200 unasked
writes per credential per day) waits in `WriteQueue.pending` and needs Face ID or the passcode; and a local notification says only
that something waits. HealthKit write permission is requested per type, right after a confirmation. The outcome is
`WriteLedger` fails closed: if it is lost, unreadable or cannot be saved the queue stops until the phone is paired
again, and a reinstall (Keychain marker without this install's flag) drops the old pairing. A menstrual-flow
create must carry `cycleStart`, 0 or 1 and never 1 for no flow (written as `HKMetadataKeyMenstrualCycleStart`, which HealthKit requires, and shown in the
confirmation); an item without it, or with it on another type, is refused. The outcome is
reported with `POST sync/v1/writes/{id}/ack` and repeated by the next sync if that failed.

## TestFlight

By hand, with the two scripts below: both need Xcode 27, the second an App Store Connect API key. In CI, with
`.github/workflows/testflight.yml`: started by hand on main or a release tag, it uploads only when asked, and the build
number must be one more than the highest in App Store Connect, whichever way that one was uploaded.

```sh
BUILD_NUMBER=2 ios/scripts/archive.sh      # unsigned archive, then an ad-hoc signature so the entitlements survive
ASC_TEAM_ID=… ASC_KEY_ID=… ASC_ISSUER_ID=… ASC_KEY_PATH=/absolute/path/AuthKey.p8 ios/scripts/upload-testflight.sh
```

The upload exports with `ExportOptions.plist` (profile "VitalStream iOS Provisioning", cloud signing through the key).
Its `teamID` is the placeholder `TEAMID`: the script puts in `ASC_TEAM_ID` (your Apple Developer team id) in its own
copy under `build/export`, and refuses to upload while the placeholder is left, so the team id never has to be
committed. Then it sends the build to App Store Connect. The key path is only handed to `xcodebuild`. Check the
exported app's entitlements before relying on a first build (`codesign -d --entitlements -`).

The Info.plist sets `ITSAppUsesNonExemptEncryption` to false, matching the export compliance answer given in App Store
Connect: the app's own end-to-end encryption uses standard algorithms through CryptoKit. Without the key, every build
waits in App Store Connect until the question is answered again and never reaches TestFlight testers.

The app icon is `VitalStream/Assets.xcassets/AppIcon.appiconset` (one 1024x1024 PNG); redraw it from the repository
root with `swift ios/scripts/make-icon.swift`.

## What later steps add

- **I4 write queue:** expiry, replay, payload-field and tier checks on top of `WriteItemSignature`, on-device
  confirmation, local notifications, polling.
- **I5 settings:** settings screen, notices, cancel of a pending reset or deletion, demo mode with synthetic data. Requesting a deletion stays web-only (there is no in-app deletion request).

## Upload over mobile data

Settings has "Upload over mobile data": Off, Recent only (default) or Everything. It is stored on this iPhone only and
never uploaded. It applies when the network is mobile data, a hotspot (expensive) or in Low Data Mode (constrained), or
when the system has not yet said which network it is (treated as metered).

| Setting | On Wi-Fi | On a metered network |
| --- | --- | --- |
| Off | everything | nothing; charging does not change that |
| Recent only | everything | the recent window (14 days at the start of a scan, then what is new); history waits for Wi-Fi or charging |
| Everything | everything | everything |

History is a re-scan, a new type's past, or anything older than the recent window. Sync diagnostics show the setting,
the network now and why uploads wait. A sync that waited goes on when Wi-Fi returns or charging starts.

### SECURITY

- The server learns nothing new: the setting never leaves the phone. It sees only that uploads arrive later.
- Retention: nothing is stored beyond one `UserDefaults` value. Nothing waits on disk in plain text; the anchors stay
  where they were, so a held history is read again later from HealthKit.
- Opt-in and opt-out: the default (Recent only) sends less over mobile data than before; Off sends nothing.
- The setting is checked before the keys are loaded and again before every batch and delete, and the path is treated
  as metered until the system reports it. Requests made with the device credential (sync, notices, write queue) are
  also sent with the system's "no expensive, no constrained network" flags while Off, so the system itself refuses them
  on mobile data, a hotspot or Low Data Mode. What still uses mobile data under Off: pairing, sign-in and the server
  health check, which the owner starts by hand, the status screen's look at the public `/alive` after a sync that got
  no answer (no credential, no data), and iOS's own HealthKit and push traffic, which VitalStream does not control.

## Location and device events

Opt-in context data (significant location changes and visits, Wi-Fi connected or disconnected, charging) is described, with its SECURITY section, in `docs/context-data.md`. The entitlements file now holds `com.apple.developer.networking.wifi-info` (enabled on the App ID); the network name is read only when its per-phone toggle is on.
