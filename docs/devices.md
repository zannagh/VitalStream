# Phones and sync

For operators and developers: how a phone pairs, signs in and uploads, what the server keeps about it outside the
database, and how it is unpaired. What the app does is in the [iOS README](../ios/README.md).

## Pairing

A phone enrolls only with the code of a setup QR (`POST /sync/v1/setup/enrol`, the account's first phone) or of a
recovery QR (`POST /sync/v1/recovery/enrol`, a new iPhone), both described in [phone keys](phone-keys.md): single-use,
stored as a keyed hash (see [token hashes](accounts.md#token-hashes)). The phone sends the code, model, OS version, its
X25519 key and the SHA-256 of its first secret; a retry with the same code and secret gets the same device, any other
use of a spent code is refused. Enrollment raises a notice. Device notices show the device's model and enrollment date.

## Device credential

`vsd_<device id, 32 hex>_<secret, 43 base64url>`, as `Authorization: Bearer`, valid for 30 days
from its last rotation; the server stores only a keyed hash of the 32 secret bytes,
`HMAC(pepper-derived key, canon("VS1","device-token",device_id,SHA-256(secret)))`, bound to its device, so a device
row someone wrote into the database cannot be given a secret they know, nor the stored secret of their own phone
(upgrading to this version signs every phone out: pair them again). The phone makes each next secret itself,
keeps it before it sends anything, and proposes it with the header `VitalStream-Next-Secret-Hash` (base64url of its
hash) on a request made with the current secret. The current secret stays valid until the proposed one is used once;
that use replaces it. Proposing the same hash again changes nothing; a different one while the first is unused gets 409
and a notice. The replaced secret is still accepted for 10 minutes (requests in flight) and cannot propose. After that,
presenting it unpairs the device with a notice: a copy of it is in other hands. A secret the device never had gets 401
only, so knowing a device id is not enough to unpair it. A credential is always checked before any limit applies, so a
correct one is never refused because of someone else's failures. Refusals are counted afterwards: for an existing
device per client address and device (30 per 15 minutes), for malformed or unknown ones per client address (300 per 15
minutes); past that the answer is 429. Accepted requests and conflicting proposals count against the device (120 per
minute). A conflicting proposal raises at most one unread notice per device.

## Sync API

The paths are under `/sync/v1`, take a bearer credential only and are matched ignoring case. The API skips the Origin
check and the session middleware: a cookie sent there is ignored. Its own middleware checks the credential before a body
is read, and a body larger than the endpoint's limit (4 KiB unless stated) gets 413. `GET manifest` answers 410 for
every account: the server signs no key manifest any more, the phone does. No new move from server keys to phone keys
starts; `GET phone-move/head` still gives the phone that holds the keys the account's newest phone manifest. `GET
phone-manifest`, `GET phone-manifest/chain` and `POST phone-manifest` answer only accounts whose phone holds the keys
(every account): the newest phone-signed manifest or a signed "no manifest" statement, the older ones on the anchored
chain, and taking new phone-signed manifests (see [phone keys](phone-keys.md)). `GET notices` is the account's notice
feed, `DELETE reset` cancels a pending reset, and `DELETE device` unpairs the device itself, and `DELETE unpairing` lets
the phone that holds the keys refuse its held unpairing.

## Manifest anchor

The server keeps, per account, the head of the phone-signed manifest chain (counter, hash and the hash of the pin) in
`VitalStream:Keys:AnchorFile`, outside Postgres, with the account's reset, deletion, revocations and pauses. Each phone
manifest is recorded there before its transaction commits and marked committed after; each write goes through a flushed
temporary file and a rename, and the directory is flushed too, so it survives a power loss. The freshness statement is
signed, and uploads accepted, only while the database holds the anchored head or one recorded since; anything else (a
database writer putting back an older chain, or a restore of an older database backup) gets 503. The server signs no key
manifest of its own any more; an entry written by an earlier server may still hold the last server manifest it anchored,
and such an account takes no phone genesis until it is reset. If the whole file is missing while accounts exist (a lost
or replaced data volume), the host stops (`VitalStream:Keys:RefuseStartWithoutAnchorFile`, on by default). An instance
without the file counts as fresh only if it has no account row at all and neither the row-tag nor the lost marker exists
next to the anchor file. A fresh instance writes the file at once, before the row-tag marker, with one empty entry under
the all-zero id (a file with no entry counts as blanked), so from then on a missing file means a lost one, claimed or
not. A file that names no account, live or deleted, vouches for none: with account rows in the database it counts as
lost too (the volume of another server). The host finds out without holding up its start: whenever the file is missing
or names no account at start, resets, recoveries and pairing are refused until the database has answered; with no
accounts there that ends, otherwise it logs an error, writes `<anchor file>.lost` and stops.
With the setting `false` it keeps running instead; while the
marker exists, resets are not carried out and recoveries and pairing are refused, since nothing outside the database
says which keys are the accounts'. Delete the marker only after restoring the file, or after checking each account's
keys, while the host is stopped. **After restoring the database from a backup older than the anchor file**, the affected
accounts stay at 503: the anchor vouches only for phone manifests it recorded, so do not remove their entries (without
an entry an account can be reset but never set up again). The owner of such an account asks for a reset (a fresh passkey
sign-in, then 72 hours); its phone then makes a new genesis. An account restored to a row without keys (still in setup)
cannot ask for a reset and stays refused; there is no way back for it yet.

## Reset in the anchor

A reset request is recorded in the anchor as an intent before its transaction commits and confirmed after; the worker
carries a reset out only once a confirmed request is 72 hours old (a due time set in the database alone does nothing),
again as an intent before the commit, finished after. Intents whose commit failed are settled at the next worker run
against the database and dropped unless it shows the step (fail closed). Cancelling clears the anchored request first,
whatever the database says. A reset forgets the phone chain and sends the account back to awaiting its phone; the next
phone makes a new genesis.

## Upload

`POST /sync/v1/batches` takes one batch: batch id, content hash, key and group epoch, the data key as the
phone sealed it to the group key, and up to 500 samples (1 MiB of ciphertext) of that one group, each with its plaintext
columns, nonce and ciphertext. The server never opens them. Every sample's type must belong to the batch's group (and
the database ties the group to the data key's); epochs must be the current ones (409: fetch the manifest again). The
content hash is `SHA-256(canon("VS1","batch",batch_id,key_epoch,group,group_epoch,hpke_enc,wrapped_dek,commit_tag))`
followed by `canon(uuid,type,start_us,end_us,source_id,payload_version,nonce,ciphertext)` for each sample in order, and
must match. The same device and batch id with the same hash returns the stored result, also after a commit whose reply
was lost; with another hash it gets 409. Sample UUIDs the account already holds, live or tombstoned, are refused and
listed in the answer; the rest is stored. Uploads of one account run one after another under a lock on its row. The
server keeps a batch's counts for 7 days (for retries), not the list of refused UUIDs: a retry works that out again.

## Upload budgets

On one UTC day a device may upload 5,000,000 samples or 4 GiB of ciphertext and an account 10,000,000 or 8 GiB; beyond
that a batch gets 429 with `Retry-After` until the next UTC midnight. The counts come from per-device daily rows
(`upload_days`) that the database trigger on samples keeps, so no samples are recounted; samples the account already
holds count too (the upload adds them to the same row), since sending them again still costs the server work, so a phone
re-sending its history spends budget but cannot loop for free. An account stores at most 60,000,000 samples or 48 GiB of
payloads (counted by database triggers on every change, so purges free room); beyond that a batch gets 413 with
`Retry-After: 86400`. A refused batch is not recorded, so the phone sends it again later, the owner gets one unread
notice per device, and the log gets a warning naming the budget (event 1 of `UploadBudget`; no counts, types or
identifiers). The numbers fit the first sync of a heavy Apple Watch wearer: 10,000 to 20,000 samples a day, so 20 to 50
million for 6 to 8 years, at about 700 bytes of ciphertext each, arrive within 4 to 10 days and stay below the account's
cap. A device may have two uploads or deletes running at a time (429 with `Retry-After: 1` beyond). Each waits at most 5
seconds for the account's lock (503 with `Retry-After: 5` after that); until the lock is taken the phone's hang-up
cancels it, after that it finishes its transaction (the phone sends the same batch again and gets the stored result)
unless the host stops. Any other request a client cancels is logged as a cancellation (event 4 of
`ExceptionBoundaryMiddleware`, status 499) rather than as an error, and the data layer's errors that only report that
cancellation are left out of the log. All six numbers are settings (`VitalStream:Uploads:DeviceDailySamples`,
`DeviceDailyBytes`, `AccountDailySamples`, `AccountDailyBytes`, `AccountMaxSamples`, `AccountMaxBytes`).

## Device deletes

`POST /sync/v1/deletes` with up to 500 UUIDs tombstones samples the device uploaded itself (others are ignored), at most
2 % of its uploads a day, but at least 20 and at most 500. Above 50 in a day the owner gets one notice for that day. The
rest wait in `pending_deletes` with a notice, until the owner confirms them on the Phones page (`POST
/account/devices/{id}/pending-deletes/confirm`, a passkey sign-in at most 10 minutes old, also when the phone holds the
keys). A tombstone reaches the change feed at once and keeps its ciphertext for 7 days. An hourly job drops the
ciphertext of tombstones older than 7 days and the tombstones after 30, one account per transaction.

## Device grants

The server seals data to a phone (queued writes) or wakes it only if the phone is listed in
`VitalStream:Keys:DeviceGrantFile`, outside Postgres and its backups, with the SHA-256 of the exact key it enrolled
with. A phone is added before its enrollment commits; an unpairing first holds it back and then removes it (also when
its row is missing or already marked unpaired). A phone kept as the last canceller of a pending reset or account
deletion stays held back: no writes, and it may sign in for nothing but `DELETE /sync/v1/reset` and `DELETE
/sync/v1/deletion`; when the request ends, cancelled, carried out, or (a reset) cleared by a key rotation or recovery,
the unpairing is completed: the phone is marked unpaired with a notice in the same transaction, and only after that
commit is its grant withdrawn, so a failed attempt is simply repeated. Whatever a path failed to finish, one rule covers
it: a held-back grant is valid only while the manifest anchor shows an open reset or deletion request for the account
(the phone is refused otherwise), and the reset worker each tick and the device grant sweep at start and each hour
complete every held-back unpairing whose account has neither in the anchor. They settle nothing before the start's
anchor file check has asked the database or while the anchor is lost (an empty file then proves no reset ended), and
each completion locks the account row, as a reset request and an unpairing do, and reads the anchor and the grants again
under it. A notice is written only for rows the update actually changed. While a reset is pending, only a phone the
grant file names counts as another canceller. A phone signs in at all only while the file names it for its account with
its stored key (suspended or not), so a phone row moved to another account in the database signs in nowhere. An hourly
sweep removes entries whose enrollment never committed, whose phone was unpaired, or whose credential expired more than
a day ago. A device row someone inserted into the database, a key swapped there, or an unpairing cleared there therefore
gets nothing sealed to it. A missing file grants nothing. **Phones paired before this file existed, or after the data
volume was lost, keep syncing but get no writes until they enrol again (a recovery QR)** (there is no backfill: the
database alone cannot prove which key is genuine).

## Unpairing

`DELETE /account/devices/{id}` (the Phones page) needs a passkey sign-in at most 10 minutes old, so the owner can unpair
a lost or stolen phone; another phone's credential stops at once (204) and a notice is raised. Another account's device
gets 404, and a repeat 204. **The phone that holds the keys is held:** the answer is 202 with `dueAt`, 24 hours later;
until then that phone keeps working and may refuse it with `DELETE /sync/v1/unpairing` (the app asks for Face ID or the
passcode first), and the notices `PhoneUnpairRequested`, `PhoneUnpairRefused` and `PhoneUnpairDone` tell the owner what
happened. A stolen passkey alone therefore cannot cut the owner off from their keys. A device a recovery waits from is
not unpaired from the web (409 `recovery_pending`): cancelling the recovery is the way. Details in [phone
keys](phone-keys.md) (unpairing from the web). While a reset or account deletion is pending, the last enrolled device
cannot be unpaired, neither from the web nor by itself nor by a replaced secret, so one device that can cancel it
remains. A device whose credential expired does not count.
