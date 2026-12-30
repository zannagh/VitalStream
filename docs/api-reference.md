# API reference

For developers of API clients and of the server: exact rules of credentials, reads and writes. Start with the guide,
[reading your data with the API](api.md).

## API credentials

### Credential

`vs_<credential id, 32 hex>_<secret, 43 base64url>`, sent as `Authorization: Bearer` to `/api/v1`. The server makes the
256-bit secret, shows it once and never stores it. It stores the verifier `HKDF-SHA256(secret, info =
canon("VS1","verify",id))`, compared in constant time. **The secret only authenticates; it opens no data.**

### Keys

A credential that reads is made with the client's X25519 **public key**. Every epoch of the key of each group it may
read is sealed to that public key (HPKE, `info = canon("VS1","receiver-wrap", user id, wrap id, credential id, key
epoch, group, group epoch)`), and nothing else is. The private key never reaches the server, and the server keeps
nothing that opens these wraps. The public key is covered by the integrity tag, so a database writer cannot swap it.
Webhooks and management keys work the same way.

### Integrity tag

Every credential row carries an HMAC-SHA256 tag over its id, account, name (shown to the phone as the consumer of its
writes), verifier, scopes, expiry, revocation and key epoch, under a key derived from the instance pepper
(`canon("VS1","credential-row")`), which is not in the database or its backups. A row someone made, revived, extended or
widened in the database fails the tag and is refused; a leaked revoke of such a row also anchors it as leaked, whatever
its scopes say. Upgrading to the version that added the name to the tag, and replacing the pepper, both invalidate every
credential: make them again afterwards. The server makes and seals no group key: a credential gets keys only through its
phone's grant ([phone keys](phone-keys.md)), and a stored wrap proves nothing. The tag also covers the creation time, so
the length of an expiry cannot be stretched.

### Scopes

`read:<group>`; `write:<group>` for exactly the group's standard-tier types (refused for a group that has none, such as
reproductive); `write:<type>` for one standard type, or for one restricted type (glucose, blood pressure, carbohydrates,
alcohol, every reproductive and cycle type) only when the request's `consentedRestrictedTypes` names exactly the
restricted types asked for; `writes:read`. Insulin delivery, medication dose events and medication records cannot be
granted, alone or through a group. What writes do with these scopes is described under [write queue](#write-queue). A
credential expires after 90 days unless asked otherwise, at most after 365.

### Management

Web session only; the API cannot reach it. The web page **API access** (`/api-access`, see [the guide](api.md)) makes,
lists, replaces (a new credential for the same groups, taken from the integrity-checked row, which waits for the phone's
approval; the old one is revoked right after, as a second call) and revokes read credentials with the same checks as
these routes. `GET /account/credentials` lists them without secrets, with last use and the networks they were used from
(IPv4 /24, IPv6 /48, up to 16). `POST /account/credentials` with `name`, `readGroups`, `writes`, `readsOwnWrites`,
`consentedRestrictedTypes`, `expiresInDays` and `publicKey` (needed exactly when it reads) needs a passkey sign-in at
most 10 minutes old; the phone grants the group keys. `POST /account/credentials/{id}/revoke` with `reason` `routine`
needs only a sign-in, so a credential can be stopped at once; `leaked` needs a passkey sign-in at most 10 minutes old.
Revoking deletes the credential's grants and any wrap left from before the move to phone keys, so the private key opens
nothing in a later backup either. `leaked` ends it at once the same way (a management key with every webhook it made)
and marks it revoked for cause. No group gets new keys: only the phone makes them (a new recovery kit gives every group
new keys). Until then, what it could read stays readable to whoever holds the private key and that data or an older
backup. Creation, revocation and the first use from a network (the very first use included) raise a notice naming the
credential.

### Revocations are anchored

Revoking a credential first records its id and expiry in the manifest anchor file (`RevokedCredentials` of the account's
entry, outside Postgres), and only then changes the row; if the file cannot be written durably the revoke fails and
nothing is revoked. A presented credential is refused when the anchor lists it, so rows of a revoked credential put back
from an older backup (with their tag and wraps) authenticate nothing, for reads as for writes. An entry is dropped by
the first anchor write after its credential has expired (an expired credential authenticates nothing); a webhook, and a
row that fails its integrity tag (a database writer may have set its expiry in the past), is anchored for good. A
credential is also refused unless its key epoch equals the anchored one (the newest committed manifest), so a `users`
row put back with an older epoch does not revive credentials a key change stopped. While the anchor is lost (`IsLost`:
the file was missing with accounts present, until the operator deletes the marker) no credential authenticates at all,
since what the file knew of revocations is gone.

### Stopped credentials

Full rotation and recovery, both removed, gave the account a new root key and stopped every credential: the same
transaction dropped every group wrap, the row stayed as a stopped credential (refused, `stale: true` in the list), and
one `CredentialStopped` notice named each. No key change on the server stops credentials any more; rows stopped before
stay listed as stopped. The owner makes a replacement from the API access page: **Create a replacement** takes the
groups from the integrity-checked row, asks for the client's public key, needs a passkey sign-in at most 10 minutes old
and the owner's confirmation, and makes a new credential and revokes the stopped one.

### Requests

The paths are under `/api/v1`, take a bearer credential only and are matched ignoring case. Like the sync API it skips
the Origin check and the session middleware: a cookie sent there is ignored. Its middleware checks the credential before
a body is read (64 KiB limit, 413 above). The credential is checked first, then refusals are charged: per client address
and credential for an existing one with a wrong secret, or revoked or expired (30 per 15 minutes), per client address
for malformed or unknown ones (shared with device credentials, 300 per 15 minutes); past that the answer is 429. An
address that has used up the unknown budget gets 429 before any lookup until its window ends. An unknown id costs the
same HKDF as a known one. The scheme name `Bearer` is matched ignoring case. Accepted requests count against the
credential (120 per minute). Data reads go by the tagged read scopes that the phone's grant in force covers, worked out
once per request; and every `/api/v1` endpoint answers 401 if it is ever reached without an authenticated caller. `GET
me` returns the credential's id, name, scopes, expiry and those readable groups.

### Reads

All `GET`; times are microseconds since the Unix epoch, UTC. The OpenAPI document is generated from the
endpoints and checked in as [`openapi/v1.json`](openapi/v1.json); the instance does not serve it. After an
intended API change, run the tests once with `VITALSTREAM_WRITE_OPENAPI=1` and commit the rewritten document. CI fails a
pull request that breaks the document. For a break everyone agreed on, give the pull request the label `api-breaking`
**before** the run: the failure becomes a notice, and the log still lists the changes.

| Endpoint | Returns |
| --- | --- |
| `types` | The readable types that have samples, with their earliest start, latest end and newest sample's start |
| `sync-status` | Per readable group: the latest sample end and when that sample was uploaded |
| `samples?type=&fromUs=&toUs=&limit=&cursor=` | Live samples of one type overlapping `[fromUs, toUs)`, by start time (\*) |
| `samples/{uuid}` | One live sample |
| `changes?limit=&cursor=` | Stores and deletes of readable groups since the cursor, oldest first; `hasMore` says if more wait |

(\*) Samples that started before `fromUs` and still run at it (a pregnancy, say) come first, however long ago they
started; a GiST index on each sample's span finds them without reading older history. `sync-status` reports the upload
time of the sample with the latest end, so a late upload of older data does not move it.

**Nothing is decrypted to answer a read.** Records leave sealed, as stored, with the sealed data keys and the group
wraps they need, in the form of a webhook message ([webhooks](webhooks.md#what-arrives)). A type of a group without a
current wrap answers 403; a sample of such a group, of another account, or deleted answers 404, so ids cannot be probed.
A record above the upload limit of 64 KiB, or whose nonce, data key or wrap has another size than VS1's, comes without
its `ciphertext` and does not fail the page. Pages hold 1 to 500 rows (default 100, 400 outside). Each request is
charged against a row budget of 10,000 per credential and minute before anything is read: a page its requested size but
at least 8, a single sample 8, `types` and `sync-status` 100 each; past that the answer is 429. A row uses one unit of
its page's charge per started 8 KiB of ciphertext, and a page ends early (with a cursor) once the next row would not
fit, so large samples such as ECGs and workout routes are readable but a page never loads more ciphertext than its
charge pays for. Every read runs in one read-only snapshot with a statement timeout of 5 seconds.

Cursors are opaque: the position is sealed (XChaCha20-Poly1305 under a key derived from the instance pepper) and bound
to the credential and the query (feed, type and range), so a cursor cannot be read, moved, or used by another
credential, account or query (400). Every query still filters by account and readable groups by itself. The change
cursor always comes back; keep it to ask later what changed since. The feed reads each readable group along its own
index, so rows of groups the credential cannot read are never scanned. Once nothing more is waiting the cursor moves to
the account's newest change, but never past what the change sequence has handed out, so a number set by hand in the
database cannot make it skip later changes. Deletions are kept for 30
days, so a change cursor whose client was last caught up more than 29 days ago answers 410: start again without one.
Replacing the pepper invalidates all cursors: clients then start their change feed from the beginning.

### Reads may rely on the key gate; writes must not

Reads hand out nothing readable: whoever presents an old credential still needs its private key, and only gets wraps
that key opened before (to cut a holder off from a group's data, revoke the credential and have the phone give the group
new keys, as a new recovery kit does). A write endpoint gains nothing from keys, so the same restored row would let a
revoked credential write. Write endpoints therefore check the credential's current state against files the database
cannot roll back (see [who may write](#queueing)), never what a key opens.

## Write queue

An API credential with a `write:` scope asks for a sample to be written; the owner's phone fetches it, checks it, asks
its owner where needed, and writes it to HealthKit. The server never writes health data itself.

### Queueing

`POST /api/v1/writes` with `idempotencyKey` (1 to 64 of `A-Z a-z 0-9 - _ . :`), `type`, `startUs`,
`endUs` (microseconds since the Unix epoch, UTC), `value` and `unit` (and `cycleStart`, true or false, for
`HKCategoryTypeIdentifierMenstrualFlow`: required there, not true for value 5, "none", and refused for every other
type) answers 202 with the write (`id`, `status`,
`tier`, …). The same key with the same request answers 200 with the same write; with a different request 409. Problem
titles are fixed texts: nothing the client sent is echoed.

* **Allow-list.** Only the types in
  [`vs1-writable-types.json`](../src/VitalStream.Authentication/Writes/vs1-writable-types.json) can be written, each
  with its one unit (HealthKit syntax), its value range and its longest span; a category type takes one of its listed
  raw values and no unit. Read-only and unsupported types, a wrong unit, a value out of range, a sample starting more
  than 30 days ago or ending more than a day ahead get 422. The iOS app mirrors the file and keeps its own table, which
  wins.
* **Tiers.** Blocked types (insulin delivery, medication dose events and records) are refused at the server, whatever
  the scopes say (422). Restricted types (glucose, blood pressure, carbohydrates, blood alcohol, alcoholic beverages and
  the reproductive group) need a `write:<type>` scope the owner consented to, and the phone asks its owner for every one
  (`every`). Everything else is standard: the first write of a credential and type needs the owner's confirmation on the
  phone (`first_use`); once the phone applied one, later ones are marked `auto`. A `write:<group>` scope covers only the
  group's standard types, never a restricted or blocked one. The phone checks each item against its own tiers and
  refuses one marked weaker.
* **Who may write.** A write is never allowed because of what the presented secret opens. The credential must be listed
  in `VitalStream:Keys:WriteGrantFile`, outside Postgres and its backups: a credential with a write scope is added
  before its row commits, and removed first thing when it is revoked (before the row is even looked up) or its account
  is reset; an hourly sweep also removes grants whose row is missing, revoked, expired or fails its integrity tag. A
  revoked credential row put back in the database, with its old integrity tag, can therefore still read what its old
  keys open, but cannot write. Its scopes must cover the type, and its key epoch must be the account's and the one the
  manifest anchor records. A missing file grants nothing: after losing the data volume, make write credentials again.
* **Which phone.** The write goes to the account's most recently enrolled phone that is paired, not expired, not waiting
  for its owner's confirmation after a reset, and listed with its stored key in the device grant file (see [device
  grants](devices.md#device-grants)), so a device row inserted or revived in the database is never sealed to; without
  one the answer is 409. It is applied there or not at all.
* **Sealing and signing.** The payload (versioned JSON with the write id, which becomes the HealthKit sync identifier,
  the type, times, value, unit, a menstrual flow's `cycleStart` as 0 or 1, and the consumer's name and credential id for
  HealthKit metadata) is padded to 64-byte buckets and sealed with HPKE to the phone's key (`info =
  canon("VS1","device",user_id,device_id,write_id)`). The queue-signing key signs
  `canon("VS1","write-item",write_id,user_id,device_id,credential_id,op,type,tier,confirmation,
  SHA-256(hpke_enc‖ciphertext),expires_at_ms)` (vector:
  [`test/vectors/vs1/write-item.json`](../test/vectors/vs1/write-item.json)). The phone checks the signature against the
  key it pinned at pairing, so a row someone put into the database without that key is refused. A write expires after 14
  days. What the phone must check for every item, including replays of rows set back to pending, is listed in
  [`test/vectors/README.md`](../test/vectors/README.md).
* **Limits.** 20 write requests per credential and minute, 2000 queued writes per credential and rolling day (counted in
  the database), and at most 50 writes of one credential waiting for the phone at once, 5 of them of restricted types;
  past any of these the answer is 429.

### Deletes

`DELETE /api/v1/samples/{uuid}` queues the deletion of a sample that this same credential wrote: one whose
write the phone reported as applied and that then came back in an upload. Any other sample, also one the phone
uploaded itself or another credential wrote, answers 404. The credential still needs a write scope for the type, and the
item goes to the phone that uploaded the sample (409 if it is no longer active); restricted types need confirmation
every time, standard types for the first delete of a credential and type. The optional `Idempotency-Key` header
defaults to one key per sample, so a repeat returns the same write. The phone checks the target's HealthKit metadata
before it deletes anything.

### Status

`GET /api/v1/writes/{id}` shows a write to the credential that made it, if it holds `writes:read` (403
otherwise); any other id answers 404. `verified` turns true, and `sampleUuid` appears, only once the phone's own sync
shows the write: for a create, a sample with the UUID the phone reported, of the same type, times and phone, uploaded
after the write was queued and not claimed by another write; for a delete, the target's tombstone from that phone. Only
a verified create marks the sample as written by the credential. A write applied but not verified after 24 hours raises
a notice naming the credential (each write is reported once).

### Phone

`GET /sync/v1/writes` hands the phone up to 20 of its writes that have not expired, shared out round robin between the
consumers that wrote them (each one's oldest first), each leased for 5 minutes (a later fetch hands an unreported one
out again). Each carries `id`, `credentialId`, `operation`, `type`, `tier`, `confirmation`, `expiresAtMs`, `hpkeEnc`,
`ciphertext` and `signature`; the phone recomputes the payload hash, checks the signature against its pinned
queue-signing key with its own user and device id, refuses anything weaker than its own tier table, and opens the
payload with its device key. It reports with `POST /sync/v1/writes/{id}/ack`: `{"outcome":"applied","sampleUuid":…}` for
a create, `{"outcome":"applied"}` for a delete, or `{"outcome":"rejected","reason":…}` with `declined`, `bad-signature`,
`not-allowed`, `target-mismatch` or `failed`. A write is reported once: the same report again answers 204, a different
one, one for a write never fetched or expired 409, another phone's write 404. Writes not applied within 14 days become
`Expired`. Finished writes (applied, rejected, expired) are deleted 30 days after they were queued, like deleted
samples' tombstones; their idempotency keys can then be used again. `PUT /sync/v1/consumers/{credentialId}/mute` lets
the owner mute a consumer from the phone: its waiting writes are rejected (`Muted`) and new ones get 403 until `DELETE
…/mute`. Only a phone that may get writes (active and in the device grant file) can fetch, report or mute. A phone
waiting for its owner's confirmation after a reset gets 403.

### Push hint (optional)

Only an instance that holds an APNs key (`VitalStream:Apns:Enabled` and the `APNS_*` variables; the host does not start
when one is missing or malformed, and the message names the variable, never its value) sends hints; every other instance
relies on the phone polling. A phone registers its APNs device token with `PUT /sync/v1/device/push-token`
(`{"token":"<hex>"}`) and removes it with `DELETE`; only a phone that may get writes (active and in the device grant
file) can register one or is ever woken, and the token is bound to the phone's grant (its hash, outside the database),
so a token set in the database alone is never sent to. When a write is queued for it, the phone gets a silent background
notification with the fixed body `{"aps":{"content-available":1},"w":1}`, at most one every 20 minutes; it says nothing
about the write, which the phone fetches over its own sync. Hints are sent from a bounded in-process queue, never in the
request that queues the write, and a token APNs reports as gone is forgotten.
