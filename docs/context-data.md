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
- Events wait in one file on the phone (readable after first unlock, not backed up, 30 days and 5,000 events at most),
  are sealed and sent with the normal sync, and follow "Upload over mobile data": they are small, so they go on
  cellular unless that setting is Off.

## Server

- `users.context_data_enabled` (off). While off, a batch of either group is refused with **423**; the phone pauses only
  those groups for six hours and everything else syncs.
- The owner turns it on or off on `/security/context`; every change needs the passphrase typed in the last 10 minutes.
  Turning it off keeps stored data and offers deletion. Deleting marks every location and device sample deleted
  with no undo window, so the hourly purge drops their ciphertext (the change feed only carries a tombstone).
- Existing accounts get the two group keys through key rotation, as for symptoms and routes (D36); phones skip a group
  without a key. Deploy the server before a phone build that sends these types.
- `/context` lists points and events for one day (UTC) in time order, in an unlocked session only. No map and no
  third-party tiles; the day is sent as a form post so it stays out of addresses and logs.

## SECURITY

**What the server sees.** Group (`location` or `device`), event type (`VitalStreamContextLocation`, `…Wifi`,
`…Charging`), time, padded size and upload time, like any sample. It does not see coordinates, accuracy, networks,
names or whether a Wi-Fi event is a connect or disconnect; those are inside the sealed payload. The type tells it that
a Wi-Fi or charging event happened, and timing leaks routine (when a phone leaves Wi-Fi). While the web session is
unlocked the server holds the plaintext for the pages and API reads that decrypt, as with health data (design D2).

**Retention.** On the phone: events stay in the log for 30 days or until 5,000 newer ones push them out (sent ones
too; the sync's anchor decides what is sent); erased at once when the feature is turned off or the phone is unpaired. On the
server: kept until the owner deletes it; deletion drops the ciphertext within an hour and the tombstone after 30 days.
Backups keep it for up to 30 days like all deleted data.

**Opt-in.** Two switches, both off: the account switch on the web (passphrase step-up) and the phone's toggle. A phone
that is on while the account is off sends nothing the server stores: the server answers 423 and nothing is retained.
**Opt-out.** Phone toggle off: recording stops and the unsent log and the Wi-Fi secret are erased. Account switch off:
uploads are refused from then on. "Delete the stored data" removes what is already stored.

**Other risks.** A leaked read key that was ticked for these groups reads this data (scopes are cryptographic, per group,
as for routes). The phone's log is plaintext in a file protected until first unlock, like HealthKit's own caches, so a
stolen unlocked phone has it. Network ids are not secret from someone who holds the phone (they can see the secret).
