# Context data: location and device events

Opt-in, off by default, per account **and** per phone. Two key groups, `location` and `device`, sealed on the phone
like health data (suite VS1). They are never writable through the API (blocked tier), and an API key needs its own
tick box (with a confirmation, like workout routes) to read each of them.

| Group | Types | Sealed content |
| --- | --- | --- |
| `location` | `VitalStreamContextLocation` | latitude, longitude (rounded to about a metre), accuracy, source (significant change, visit arrival or departure, Wi-Fi change) |
| `device` | `VitalStreamContextWifi` | Wi-Fi connected or disconnected, with the network's name (only if the per-phone toggle is on) or a stable id |
| `device` | `VitalStreamContextCharging` | charging started or stopped |

## What the phone records

- Location: significant location changes and visit monitoring (the battery-friendly way), plus one fix when the Wi-Fi
  network changes. No continuous GPS and no `location` background mode in `Info.plist`.
- Authorisation: When In Use is requested when the owner turns the feature on; Always only when they tap "Allow in the
  background" afterwards, which is what lets iOS start the app for a move or a visit.
- Wi-Fi events: connected and disconnected. The network is a hash (HMAC-SHA256 with a 32-byte secret that is made on
  the phone and never leaves it, truncated to 6 bytes) of the router's gateway address, unless "Record Wi-Fi network
  names" is on. Only then is the network's name read at all (`NEHotspotNetwork.fetchCurrent`, which needs the
  `com.apple.developer.networking.wifi-info` entitlement, now in the entitlements file, and location access); if it
  cannot be read, the gateway hash is used. A gateway hash is coarse: networks that share a router address share an id.
- Charging changes are recorded when the app runs or wakes, comparing with the last state it saw.
- The phone records only while its toggle is on **and** the last verified manifest lists the two groups; it checks that
  before recording and before sending. When the manifest drops them, recording stops and the unsent log is erased.
- Events wait in one file on the phone (readable after first unlock, not backed up, 21 days and 5,000 events at most;
  event numbers are never reused, even after a wipe or an unreadable file; nothing older than 21 days is sent). They are sealed and sent with the normal sync, dropped from the
  file once acknowledged, and follow "Upload over mobile data": they are small, so they go on cellular unless that
  setting is Off.
- A Wi-Fi join takes one location fix at reduced accuracy (about 100 m), at most once in ten minutes.

## Server

- The account switch is the **signed key manifest**: the `location` and `device` group keys are listed in it only while
  the owner has context data on. Turning it on or off publishes a new manifest (counter up, signed with the identity key
  in the unlocked session), so a database writer cannot turn it on: the upload check also needs the group in the
  anchored manifest. `users.context_data_enabled` mirrors it for the pages. A full key rotation and an account reset start with it off.
  A manifest is published only if the stored one is the anchored one and signed by the
  unlocked identity key. Every other manifest (a group rotation, a new queue-signing key) carries the context state of the signed manifest it
  replaces, never the database flag. Turning it on for an account older than this feature first creates the two group
  keys.
  While off, a batch of either group is refused with **423**; the phone pauses only those groups for six hours and
  everything else syncs. "Sync now" ends that pause too.
- The owner turns it on or off on `/security/context`; every change needs the passphrase typed in the last 10 minutes.
  Turning it off keeps stored data and offers deletion. Deleting marks every location and device sample deleted
  with no undo window, so the hourly purge drops their ciphertext (the change feed only carries a tombstone).
- Existing accounts get the two group keys when the owner turns context data on (or by key rotation); phones skip a
  group without a key. Deploy the server before a phone build that sends these types.
- `/context` lists points and events for one day (UTC) in time order, in an unlocked session only. No map and no
  third-party tiles; the day is sent as a form post so it stays out of addresses and logs.

## SECURITY

**What the server sees.** Group (`location` or `device`), event type (`VitalStreamContextLocation`, `…Wifi`,
`…Charging`), the time rounded down to the minute (the exact time is inside the sealed record), upload time, and one
fixed size: every context event is padded to the same length before sealing. It does not see coordinates, accuracy, networks,
names or whether a Wi-Fi event is a connect or disconnect; those are inside the sealed payload. The type tells it that
a Wi-Fi or charging event happened, and timing leaks routine (when a phone leaves Wi-Fi). While the web session is
unlocked the server holds the plaintext for the pages and API reads that decrypt, as with health data (design D2).

**Retention.** On the phone: unsent events stay for 21 days (inside the 23 days a deletion's tombstone lasts at least: 30 days, minus the undo window deletion skips, so nothing
is resent after its tombstone is gone) or until 5,000 newer ones push them out; sent ones are dropped; erased at once when the feature is turned off or the phone is unpaired. On the
server: kept until the owner deletes it; deletion drops the ciphertext within an hour and the tombstone after 30 days.
Backups keep it for up to 30 days like all deleted data.

**Opt-in.** Two switches, both off: the account switch on the web (passphrase step-up, signed into the manifest) and the
phone's toggle. A phone that is on while the account is off records and sends nothing; if something reaches the server
anyway it answers 423 and retains nothing.
**Opt-out.** Phone toggle off: recording stops and the unsent log and the Wi-Fi secret are erased. Account switch off:
uploads are refused from then on. "Delete the stored data" removes what is already stored.

**Other risks.** A leaked read key that was ticked for these groups reads this data (scopes are cryptographic, per group,
as for routes). The phone's log is plaintext in a file protected until first unlock, like HealthKit's own caches, so a
stolen unlocked phone has it. Network ids are not secret from someone who holds the phone (they can see the secret).
