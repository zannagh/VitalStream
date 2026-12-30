# Keys held by the phone: formats

Status: every account uses these formats from setup on (see "Setup" below). No account has server-made keys any more.

The phone makes and holds an account's private keys. The server stores the public keys. It stores health records from
the phone in encrypted form. This page fixes the bytes, so the server (C#) and the phone (Swift) agree.

**Words used**

- **RK**, root key: 32 random bytes that lock the other private keys.
- **IK**, identity key: signs for the account.
- **Group key**: opens one kind of data, such as sleep.
- **QSK**: the server's signing key.
- **Manifest**: the signed list of an account's keys.
- **Epoch**: a key's version number.
- **Pin**: what a phone or client remembers from the last manifest it accepted.

## Building blocks

| Job | Algorithm | Why |
|---|---|---|
| Sign | Ed25519 | Already used; in CryptoKit and libsodium |
| Group and sealing keys | X25519 | Already used |
| Lock a key | HKDF-SHA256, then ChaCha20-Poly1305 | Both in CryptoKit; today's XChaCha20 is not |
| Hash | SHA-256 | Already used |

`canon(a, b, …)` is the existing encoding: each field is a 2-byte big-endian length, then its bytes. Text is UTF-8. Numbers
are 8-byte signed big-endian. Ids are 16 bytes in network order. Each thing has exactly one encoding; a reader encodes
again what it read and refuses any difference.

Every message starts with `"VS1"`, a label and, for the new ones, the version `2`. Labels never repeat, so a signature or
lock made for one purpose fails for any other:

| Label | Purpose |
|---|---|
| `manifest`, `ik-rotate` | Today's format, unchanged |
| `key-manifest` | New manifest |
| `key-change` | The old IK's signature over a change of IK |
| `key-seal` | A private key locked under RK |
| `recovery-seal` | RK locked under the recovery code |

The fingerprint of a phone-held IK uses the role `phone-ik`, so it never matches a server-made key.

## Manifest, version 2

`signed = canon(body, signature)`; the signature is Ed25519 by the IK over `body`. A routine rotation (change 3) may
add a third field, the pinned phone's co-signature: `canon(body, signature, co-signature)`, the co-signature Ed25519 by
the upload key of the phone the pin lists, over `canon("VS1", "key-cosign", 2, SHA-256(body))`. Any other change with a
third field is malformed. `body` is `canon` of:

| # | Field | Bytes | Rule |
|---|---|---|---|
| 0 | `"VS1"` | 3 | |
| 1 | `"key-manifest"` | 12 | `"manifest"` is refused as a downgrade |
| 2 | version | 8 | 2; anything else is an unknown version |
| 3 | `"phone"` | 5 | Says that a phone holds the keys |
| 4 | account id | 16 | |
| 5 | key epoch | 8 | ≥ 1 |
| 6 | counter | 8 | ≥ 1 |
| 7 | signing time, unix ms | 8 | ≥ 1, at most one day ahead of the clock |
| 8 | SHA-256 of the previous signed manifest | 32 | Empty only for change 1 |
| 9 | change | 8 | 0 to 4, see below |
| 10 | IK public key | 32 | |
| 11 | previous IK public key | 0 or 32 | Present for changes 2, 3 and 4 only |
| 12 | previous IK's signature | 0 or 64 | Same |
| 13 | signing phone's id | 16 | Must be the listed phone |
| 14 | phones: (id 16, X25519 sealing key 32, Ed25519 upload key 32) | 88 | Exactly one |
| 15 | groups: (name, epoch 8, X25519 key 32), repeated | | Known names, ascending, epoch ≥ 1 |
| 16 | grants: (id 16, SHA-256 of the signed grant 32), repeated | | Ids ascending, hashes distinct, at most 256; grants in [web-reading.md](web-reading.md) |

Fields 14 to 16 are themselves `canon` lists; their sizes include the 2-byte lengths. Every public key must be canonical and
not of small order. No signing key and no sealing key may appear twice.

| Change | Meaning | Who must confirm |
|---|---|---|
| 0 | Same IK and key epoch | nobody |
| 1 | First manifest; key epoch 1, counter 1 | first use |
| 2 | Handover from server keys | always the owner |
| 3 | Routine change of all keys | nobody when the pinned phone co-signed it and it keeps that phone, the owner is told; otherwise the owner |
| 4 | Change because a key may have leaked, or recovery | the owner |
| 5 | Time correction: same content, earlier time | the owner |

For changes 2, 3 and 4 the old IK signs
`canon("VS1", "key-change", 2, account, old IK, new IK, key epoch, change, previous hash)`.

### Order of the checks

Both languages check in this order and give the same reason for a refusal:

1. Encoding, label, version and field rules.
2. Account.
3. Time: at most one day ahead.
4. IK signature, then the old IK's signature.
5. The rules below.
6. For change 3 against a pin: a co-signature must be the pinned phone's upload key's (`bad_cosignature`); without one,
   or when the change names another phone (a move to a new phone), the owner must confirm.

**Change 3 needs the current phone or the owner.** A change 3 brings new phone keys, and the phone's id may stay, so
neither the id nor the new keys say the current phone agreed. Only the pinned phone's upload key can say that, by
co-signing. Without it, every device asks the owner, as for a change for cause. **A change 3 to another phone always
needs the owner**, co-signed or not: the old phone's agreement alone could come from a stolen phone whose passcode is
known (vector `vs1/phone-manifest.json`, "rotation that names another phone, co-signed by the pinned phone").

**Against a pin.** The identical manifest is accepted again. Otherwise the counter must be exactly one higher, field 8
must be the pin's hash, and time must not go back. With change 0 the IK and key epoch stay. With changes 3 and 4 the pinned
IK signs and the key epoch rises by one. Changes 1 and 2 are refused.

**Keys never come back.** The pin keeps the phone, the newest key of each group with the key epoch that listed it, and the
SHA-256 of every public key it has ever seen, in any role.

- With change 0 the phone's id and both its keys stay the same.
- With changes 2, 3 and 4 the IK and both phone keys must be unused. The id may stay.
- A group keeps its key only within one key epoch. Otherwise it needs a higher group epoch and an unused key. So a group
  left out of a leak rotation cannot return with its old key.

A client that starts at first use, or at a handover, knows only keys it has seen itself.

**Handover.** Needs the last old manifest and its pin. The counter and key epoch rise by one, field 8 is that manifest's
hash, the pinned IK signs, every group is new, and no key from the old manifest (IK, QSK,
groups) is used. The owner must always confirm: the server once held
the old IK, so its signature alone proves little.

**First use.** The account, the IK fingerprint, and the lowest allowed key epoch and counter come from the phone or the
recovery kit, never from the server.

**Signing.** Apple's signatures differ each time, so signing twice would make two manifests with one counter. The phone has
one locked slot per account:

1. It checks the new manifest against its own pin, with the same rules as every other device.
2. It stores the signed bytes, then sends them.
3. Signing the same manifest again returns the same bytes, while it waits and among the kept confirmed ones. A different
   manifest with a waiting counter is refused.
4. Up to 16 manifests may wait for the server. Each new one, a rotation for cause too, builds on the last waiting one,
   and they are sent together up to the first future-dated one that has no correction after it: that one and those
   after it go only with their correction. Confirming one confirms those before it and moves the pin on.
5. It keeps the last 17 confirmed manifests. If the server loses some, the phone sends the same bytes again, never
   newly signed ones. After a crash it sends the waiting bytes as stored.

The slot store keeps all of this as one piece, the count of future-dated manifests too. Losing that count would let a
phone without a server time sign more future-dated manifests than one correction may repair.

**The slot store.** One file per account, in a folder excluded from backups:

- **Sealed to this phone.** The file is sealed to a Secure Enclave key: `ephemeral P-256 public key (65) ‖ ChaCha20-Poly1305`,
  the key HKDF-SHA256 of the shared secret, salted with both public keys. The associated data names the account. The
  Secure Enclave key is kept only in its wrapped form, in the slot folder itself (`slot.key`, the only place the app's
  store takes it from), so the next slot write flushes it: no Keychain item, no prompt. That key file is written once,
  only when it does not exist, under its own file lock, and never replaced.
- **Lost, never new.** A copy on another phone, a backup restored to another phone, a file moved to another account or
  changed bytes do not open. The slot then counts as lost; only the recovery code helps. A missing file is lost too.
- **A new account needs the server's word.** A slot for a new account starts only with proof that the server holds no
  manifest for the account (`NoServerManifest`). No HTTP status is that proof: 409 also answers a device-secret conflict.
  The proof is the server's signed "no manifest" answer (below) to a fresh 32-byte challenge the phone sent: the
  answer's queue-signing key must match the fingerprint in the phone's pairing record, and its statement must name the
  account the phone takes from its own pin and the phone's challenge, within five minutes of the phone's clock. Its only
  constructor checks exactly that. Nothing in the app calls it yet; the caller that comes with the move must pass the
  pairing record and the pinned account, with a test. The verifier also refuses a second genesis against a pin (shared vector "second genesis against a pin"). The
  recovery path for a lost slot comes later.
- **After a reset: set aside, never dropped.** The phone never drops a slot on its own. With the signed "no manifest" and
  the owner's "yes, this account was reset" (at most 10 minutes old), the old
  slot, readable or not, is renamed to `<slot>.<ms>-<id>.archived` and a new account's slot takes its place. Archived
  files are kept and never read by the store. The owner's "yes" (`OwnerResetConfirmation`) can only be made by a
  successful device-owner authentication (Face ID, Touch ID or the passcode, through the app's authenticator). The
  setup screen asks for it when a setup QR is for an account whose slot this phone still holds from before the reset,
  and sets the slot aside right after the signed "no manifest" was checked. Sync state belongs to the device id, so the
  new pairing syncs what HealthKit holds from the start.
- **A key that never opens.** Only a Secure Enclave key the Secure Enclave cannot open or decode counts, and only while
  the phone is unlocked and its protected data is available; a key file that cannot be read does not. After 3 such
  failures, the first and last at least 24 hours apart, the key, and every slot sealed to it, counts as lost
  (`slotKeyLost`) and the app offers recovery. Within one boot the span is measured on the clock nobody can set (time
  since boot, sleep included); across a restart on the wall clock. Failures older than 7 days, or after now (a clock set
  back), are forgotten. A key that opens clears the count (`slot.key.failures`, in the slot folder, which is left out of
  backups before the key file is written).
- **Retry, not lost.** A key file or Secure Enclave key that cannot be used now (before the first unlock after a
  restart) throws `slotKeyUnavailable`, until the rule above says it never will, a folder that cannot be used now `slotStoreUnavailable`, and a key agreement that
  fails its own error. None of them makes a new key or counts as lost. If only the folder's flush fails after a write,
  `writtenNotFlushed` says the new file is in place: signing again returns the stored bytes, after flushing the folder.
- **Never back to new.** No change of a slot makes it a new account's again (`newAccountUnproven`).
- **One caller at a time.** Each change holds an exclusive file lock, also against an app extension in another process.
- **Whole writes.** The new slot is written to a temporary file, flushed to the drive (`F_FULLFSYNC`), and renamed over the
  old one, then the folder is flushed, so a crash leaves the old slot or the new one. Temporary files a crash left are
  removed when the store opens, each under its owner's lock. An unchanged slot is not written.
- **Every field.** The file holds every field of the slot in canonical fields, lists as a count and their items. A test
  counts the fields of each stored type, so a new field cannot be left out unnoticed. Reading encodes the slot again and
  refuses bytes that differ (`malformedEncoding`).

**No way back.** Code that holds a new pin never reads the old format.

### Wrong clocks

A device refuses a manifest signed more than a day ahead of its own clock. So a phone set to 2036 could lock everyone out
until 2036. Two rules prevent that.

**Rule 1: the phone checks the time before it signs.** It signs with its clock, or with the last manifest's time if that
is later, so time never goes back. It asks the owner "Is today 4 December 2026, 14:05?" when:

- there is no earlier manifest, or the last one is more than 30 days old,
- the server gives no time, or a time more than 10 minutes off.

The owner's "yes" answers one question: for signing or correcting, for one manifest, with the date and reasons shown.
It counts for 10 minutes from the answer, by the phone's own clock, if the date to sign is within 10 minutes of the date
shown. An answer older than the question counts for nothing. The server's time can only cause the question;
it never blocks signing and never sets the date. If the last manifest is more than a day ahead of the phone's clock,
only a time correction may follow.

**Rule 2: a time correction repairs future-dated manifests.** It is a manifest with change 5, signed by the same IK:

- It follows the last future manifest: next counter, its hash.
- It keeps that manifest's key epoch, IK, phone, groups and grants. Only the time may be earlier.
- Its time is at most a day ahead of the clock, and not before the last good manifest or an earlier correction.
- It may only re-date manifests after both. A run that holds an earlier correction cannot be corrected again.
- After a handover, it is not dated more than a day before the old manifest's counter (server milliseconds). Every device
  that accepted the handover keeps that lower bound.
- "Future" means more than a day after the correction's own time. A device whose clock is still wrong decides the same.

The whole run is checked in order, by all rules except the date bound. At least one manifest must be in the future, and
all new ones in the run must be. One correction repairs at most 16 future manifests. Each device keeps what its last 17
manifests changed, and their times, for this. The phone refuses to sign a 17th future manifest; "future" is measured
against the earlier of its clock and the server's. With a server time the run is measured from the
manifests' times. Without one there is no second clock, so every manifest signed since the last measurement counts as
future on top of it. The owner's "yes" is also bound to the manifest's content.

Nothing is accepted until the correction is valid and the owner agrees. The owner sees:

- the date of the last good manifest,
- every future manifest, also those this device already accepted, with its date and its IK, phone, group and grant
  changes. A device with a correct clock sees the same.

An ordinary check never accepts a correction, also not at first use. A new device that only sees a correction waits
for the next manifest.

**A phone clock a year fast.** The phone asks the owner, because the server's time differs; an owner who says yes
signs a manifest a year ahead. The server refuses it, and the phone keeps signing on top of it, asking each time. While
the clock is still wrong nothing can be corrected. Once the clock is right, the phone signs only a correction, and sends
the waiting manifests with it. The server takes such a run as a whole, by the correction rules above (see "The server").

**Good manifests first.** A correction run holds only future-dated manifests and the correction, as every verifier
checks it as a whole. If manifests that are not future-dated wait before the future ones, the phone refuses to correct
and names them; they go to the server alone first. Once the server confirms them, the correction covers only the future
ones. If 16 future manifests wait, signing another asks for the correction, not for the server.

**The correction's time** is the phone's clock, or if later the last good manifest's time (at most a day ahead, or it
would not be good), a waiting earlier correction's time, or the handover's lower bound. The owner is shown today by
the phone's clock and, apart from it, the date the correction will carry. If a future manifest is then less than a day after it, no time fits, and the phone says so
instead of signing a correction no device would accept.


### Known limits

- **A relaying server can strip a co-signature.** The co-signature is part of the signed bytes the chain hash covers, so
  a server that drops it changes what devices see: they ask the owner for that rotation, and when the phone's next
  manifests name the hash of the co-signed bytes, a device that took the stripped copy refuses them (`broken_chain`)
  until it is given the stored bytes again. Denial of service only, which a server can cause anyway.
- **The phone does not co-sign yet.** `SignedPhoneManifest.coSigned` makes the co-signature from the pinned phone's
  upload key; the phone signs no change 3 until the phone-to-phone move (opt-in PR 10), which calls it before storing and
  sending a rotation. Until then every change 3 would ask the owner.
- **A stolen IK together with the phone's upload key can move the account.** With both it can co-sign a change 3 to
  keys of its own, and devices only tell the owner. A stolen IK alone needs the owner's confirmation on every device.

- **The app does not use the slot store yet.** Building the proof, setting a slot aside after a reset and the
  never-opens rule exist in VitalStreamKit; the screens that ask the owner come with the move and recovery flows.
- **A key that never opens leaves its file in place.** `slotKeyLost` says so; making a new key is part of recovery.
- **A reset carried out before the anchor kept its counter** gets 503, never the signed "no manifest" answer: the anchor
  cannot tell it from a restored database. Such an account goes the recovery path.

- **An older copy of the slot on the same phone opens.** The seal binds the phone and the account, not a version. A copy
  written back on the same phone loads, and the phone could sign a waiting counter again with other bytes. Only the
  server's counter and hash checks stop that, by the verifier rules (shared vector "same counter, other content"), which
  `POST /sync/v1/phone-manifest` applies.

- **A server that never confirms stops the phone after 16 waiting manifests.** It can stop the service anyway.

- **A server that lost more than 17 confirmed manifests** cannot get them back from the phone. The account needs a new
  phone set-up.

- **A phone that never gets a server time stops after 16 manifests in a row,** even with a correct clock. It signs again
  once the server gives a time.

- **A device that started on a future-dated manifest has no lower bound for a correction.** It never saw a good
  manifest, so its owner is shown "unknown" for the last good date and must judge the corrected date alone.

- **Remembered hashes grow without a limit.** Only manifests signed by the IK add to them: at most 16 each. The server
  takes at most 32 new manifests per account in any 24 hours.

## Locked keys

`sealed = salt(32) ‖ ciphertext(32) ‖ tag(16)`, 80 bytes in all.

- `key = HKDF-SHA256(secret, salt, info = context, 32 bytes)`. The secret is RK (32 bytes) for
  `key-seal` and the recovery code (20 bytes) for `recovery-seal`; any other length is refused.
- ChaCha20-Poly1305 with `key`, a nonce of 12 zero bytes and `context` as associated data. The random salt gives every
  lock its own key, so the fixed nonce is used once per key.

| What | `context = canon(…)` |
|---|---|
| IK or group key under RK | `"VS1", "key-seal", 2, account, key epoch, target, group epoch, public key` |
| RK under the recovery code | `"VS1", "recovery-seal", 2, account, recovery id, key epoch, IK public key` |

`target` is `identity` (group epoch 0) or a group name. Before sealing and after opening, the private key must
match the public key in the context. `key epoch` is RK's: old group keys are locked again under each new RK. An RK from the recovery code counts only
once the IK it opens matches.

**Recovery verifier.** The server keeps `HKDF-SHA256(ikm = recovery code, salt = none, info = canon("VS1",
"recovery-verify", 2, account, recovery id), 32 bytes)` instead of the code, so it can let one recovery through a freeze.
Its own label: it never equals a key that opens the recovery seal. A code of another length than 20 bytes is refused.

## The server's keys at the move

At the move to phone keys the server seals the keys it held to the phone's one-time X25519 key: HPKE base mode
(DHKEM X25519 HKDF-SHA256, HKDF-SHA256, ChaCha20-Poly1305), empty aad, `info = canon("VS1", "key-handoff", 2, account,
move id, counter of the last server manifest, SHA-256 of that manifest)`. The payload is `canon(identity seed (32),
canon(name, group epoch, X25519 private key (32), …))`: every epoch of every group the last server manifest lists, names ascending by their bytes, epochs
ascending within a name, each at least 1, nothing twice. The phone takes the account, the move and the last server
manifest from its own pin and the move it started, never from the server's answer. It refuses a handoff that does not
open (`unreadable`), breaks the layout (`malformed`), carries another identity key than the one it pinned
(`identityMismatch`), or whose newest key of a group is not exactly what the last server manifest lists, or that holds
another group (`groupMismatch`). Older epochs are taken as they are; the move's test read checks them. The identity key
handed over is the one whose `key-change` signature the change 2 manifest carries.

### What the move must do (checklist for the server's move)

Built as described in "The move" below, except where it says otherwise.

- Start only from the owner on the web: a fresh passkey sign-in, the passphrase within 10 minutes, the typed words. The
  move code (128 bits, 15 minutes) is used once.
- `RecordPhoneMove` notes the move in the anchor, bound to the committed server manifest's counter and hash, only while
  nothing is proposed. The handoff is sealed with the keys of that manifest only.
- The change 2 manifest is checked against the last server manifest (`VerifyHandover`) and taken as the first phone head
  only when it names that counter and hash.
- One transaction stores the manifest, the pin and the seals, sets `key_authority = Phone` and marks the server manifest
  superseded. The anchor records the move once the phone head is committed, for good: no server-format proposal is taken
  for the account again, and `GET /sync/v1/manifest` answers 410.
- **The old keys go.** Once the move is confirmed, the server erases the old identity key's seed and every group's
  private key from the live database (the wrapped identity key and the wrapped group keys; their public keys stay, so
  old data and old wraps still name them) and drops them from memory, and the anchor records the erasure with the move.
  Every key wrap goes in the same transaction: the passphrase and recovery wraps of the old root key, and every
  credential wrap, also of expired credentials. The backup taken before the move is the only copy of the old private
  keys. **Residual:** the database's own backups and write-ahead log keep the erased rows until they age out; whoever
  reads those within that window still finds the old wrapped keys (and needs the passphrase, the recovery code or a
  credential secret to open them).
- API readers and webhook keys are paused, not deleted, until the phone re-approves them (see "API keys and webhooks at the
  move"). **Decision (#218):** write keys and management keys are not revoked in the switch, as first planned; the move
  is refused while any is in force (`HasClients`), so the owner deletes them first. Revoking them inside the switch would
  add anchor writes before its commit.
- Other paired phones are unpaired with a notice. **Not yet:** a move is refused while another phone is paired
  (`OtherDevices`).

## API keys and webhooks at the move

**Paused, not deleted.** A key that only reads (with a receiver key, no `write:` or `writes:read` scope, no management
scope) and a webhook's key may stay through the move. Their wraps held the server's group keys and go with every other
wrap; the switch sets `paused_at` on each credential and the webhook's state to `Paused`, in its transaction. Write keys
and management keys still refuse the move (`HasClients`; the decision above).

**New readers and webhooks after the move** (PR 12a). On a phone-keyed account the web makes them without keys and the
phone approves them like any paused key:

- `POST /account/credentials` and `POST /account/webhooks` sit behind the owner's step-up (`OwnerStepUpFilter`): a
  passkey sign-in at most 10 minutes old.
- `PhoneCredentialIssuer` (readers) and `WebhookIssuer` with `PhoneApprovalKeySource` (webhooks) make the credential with
  its secret and verifier but no wraps, under the account lock and only while the account is still phone-keyed. It
  starts paused with the reason `New` (`pausedFor: new`), a webhook in the state `Paused`. The answer carries
  `awaitsPhone: true`, and the page says to approve it on the phone after comparing the eight words.
- The phone lists it in `GET /sync/v1/credential-grants` and approves it with a credential grant (below). Until then a
  reader reads nothing and a webhook sends nothing but keeps what arrives; a webhook not approved within 7 days is
  stopped, as after the move.
- Only a reader with a receiver key, or a webhook, is made this way. A write client (it needs its own signing key)
  answers `409 {"reason":"phone_keys"}`; write clients came with PR 12c and 12d. The web offers no new secret and no
  resume for an existing webhook (the routes are gone).

**Management keys after the move** (PR 12b; the owner's decision: one tap per webhook). The server holds no group key, so
a management key cannot hand any out; instead every webhook it makes waits for the phone:

- **The key.** `POST /account/management-keys` sits behind the owner's step-up (`OwnerStepUpFilter`, as above).
  `PhoneCredentialIssuer.CreateManagementAsync` makes it with no wraps, under the account lock and only while the
  account is phone-keyed. It needs no approval and is in force at once: 24 hours by default, 7 days at most. Its scopes
  are as before (make and change webhooks, read delivery logs, the groups its webhooks may send); the agent's public key
  is still asked for and kept, but nothing is sealed to it.
- **The agent's webhooks.** `GET /api/v1/webhooks/keys` answers `awaitsPhone: true` and no groups. `POST
  /api/v1/webhooks` then takes no wraps (any wraps answer `409 phone_keys`; a group the key may not hand out `403`).
  The hook is made as the owner's is on the web (`PhoneApprovalKeySource`, now with the management key as `IssuedBy`):
  no wraps, paused as `New`, `awaitsPhone: true` in the answer. The server picks the webhook key's id; a
  `credentialId` the agent sends is ignored, as nothing is bound to it yet (PR 12b-2). A new secret
  (`/rotate`) answers `409 phone_keys`; resuming it answers `409`, as only the phone resumes it.
- **The phone.** `GET /sync/v1/credential-grants` lists it like the owner's webhook, plus `madeBy` (the management key's
  name). The phone says an agent made it before the owner compares the eight words and approves it with a credential
  grant. Not approved within 7 days, it stops.
- **When the key ends** (PR 12b-2). Revoking a management key, or its running out, ends the webhooks it made that the
  phone never approved (`CredentialRevocation.RevokeUnapprovedAsync`): their keys are revoked and the webhooks
  stopped. On revoking this happens at once; for a key that ran out, the webhook worker's hourly sweep does it
  (`ManagementKeyExpiry`), and meanwhile the phone's list leaves them out and a grant for one answers `409 stopped`.
  Webhooks the phone approved keep sending.
- **What a leak gives away.** The key holds no group key and reads no data. A leaked key can make webhooks, but each one
  sends nothing until the owner approves it on the phone, after comparing the eight words of a receiver key they
  expect. Revoking it "as leaked" (PR 12b-2) needs the owner's step-up (a passkey sign-in at most 10 minutes old) and
  ends, in one step, the key and every webhook it made, approved or not (`RevokeLeakedAsync`; the leaked mark is
  anchored as before). No group is rotated: the key never held one, and changing the keys is the phone's. A reader,
  writer or webhook key revoked as leaked is likewise ended at once and marked revoked for cause; its groups keep their
  keys. If a private key may have leaked too, the owner makes a new recovery kit on the phone, which gives every group
  new keys.
- **Clients.** `manage.py`, and `WebhookManagementClient` of the .NET and TypeScript packages, send no wraps when the
  keys answer says `awaitsPhone`, and report that the webhook waits for the phone (`AwaitsPhone`/`awaitsPhone`).

**Write clients after the move: the format** (PR 12c). The server holds the queue-signing key, so under phone keys its
signature on a write proves nothing about who asked for it. A write client therefore gets its own Ed25519 signing key,
and the phone checks every write against it:

- **The grant.** The phone approves a write client with a credential grant of access `"write"`: the same layout, with
  the client's signing key in the key field and the groups it may write. No group key is wrapped for it. Only a credential
  grant may say `"write"`, and its key must be an acceptable Ed25519 key. Vector: `vs1/credential-grant.json`.
- **The signature.** The client signs each write it asks for (vector `vs1/client-write.json`):
  `canon("VS1", "client-write", 1, user_id, credential_id, idempotency_key, "create", type, start_us, end_us, value_bits,
  unit, cycle_start, signed_at_ms)` for a new sample and `canon("VS1", "client-write", 1, user_id, credential_id,
  idempotency_key, "delete", sample_uuid, signed_at_ms)` for a deletion. `value_bits` are the value's IEEE 754 bits
  (negative zero as zero), `unit` is empty when none is given, `cycle_start` is `"true"`, `"false"` or empty.
- **Who checks.** The server at intake, within five minutes of its clock. The phone, before it applies a write: the grant
  is its own, listed in its manifest, of access `"write"`, covers the write's group and has not expired; the signature
  verifies with the grant's key over the write as the phone decrypted it; the idempotency key was not applied before.
- **Never signed:** a NaN or infinite value. Clients refuse to sign one (its bits could carry any NaN payload), and the
  server's write rules refuse it at intake.
- **Making and approving a write client** (PR 12d). On a phone-keyed account, `POST /account/credentials` takes a write
  client of whole groups (`writes` naming groups only, no reads, no `readsOwnWrites`) with `signingKey`, its Ed25519
  public key (base64). It is made like a reader there (no wraps, paused as new, `awaitsPhone`), its signing key kept in
  the credential's public key. A single restricted type, reads or `writes:read` answer `409 phone_keys`; a `signingKey`
  on any other account is a bad request. The phone's list names it `writer` with its signing key; the phone approves it
  with a write grant of exactly its groups and no wraps (`wraps` otherwise). A write grant for any other credential, or
  a read grant for a writer, is refused (`access`), and reading never serves a write grant.
- **Signed writes at intake** (PR 12e). On a phone-keyed account `POST /api/v1/writes` takes `signedAtMs` and
  `signature` (base64 of 64 bytes) in the body; a deletion takes them in the headers `VitalStream-Signed-At` and
  `VitalStream-Signature`. They come together or not at all (422). Under the account lock the write must be from a write
  client (`IsPhoneWriter`) with a write grant in force (listed in the newest manifest the anchor vouches for, verified,
  of access `write`) that covers the type's group, and the signature must verify over exactly this write within five
  minutes of the server's clock. Refusals are 403 problems: no signature, not approved, or a signature that does not
  verify. The write rules run first, so a NaN or infinite value is refused (422) before any message is built. On such
  an account the write grant stands in for the server's manifest anchor and key epoch, which no longer exist there.
- **To the phone.** The queue stores the signature and its time (`write_queue.client_signature`,
  `client_signed_at_ms`); `GET /sync/v1/writes` gives each signed write `clientSignature`, `clientSignedAtMs` and
  `clientGrant`, the client's write grant as stored now. The phone checks that grant against its own manifest.
- **The words for a writer** (PR 12f). The phone shows a write client's eight words over its **signing key** under the
  fingerprint role `api-signer` (`SHA-256(canon("VS1", "fingerprint", "api-signer", key))`, vector
  `vs1/client-write.json`: `client_words`), and the client tools print them the same way, so an X25519 receiver key can
  never stand in for a signing key or the other way round.
- **Approving a writer on the phone** (12f). The approval screen names it a write client that asks to write its groups;
  the grant it signs has access `write`, the writer's signing key, exactly the writer's groups (no narrowing, no
  widening screen) and no wraps. An earlier grant counts only if its access matches the kind.
- **The phone's check before it applies a write** (12f, `ClientWriteCheck`). With its own write grants in the write
  context (`PhoneWriteTrust`: identity key, key epoch and the grants its newest manifest lists), the phone refuses any
  write that lacks the client's signature, signing time or grant; whose grant is not one it signed (identity key), not
  for this credential, not at its key epoch, not listed, not of access `write` or not covering the type's group
  (`not-allowed`); or whose signature does not verify with the grant's key over the write as the phone decrypted it, or
  is dated more than five minutes ahead or older than a write lives (`bad-signature`). The server puts the client's
  idempotency key into every sealed payload for this. The ledger keeps `"<credential>/<idempotency key>"` of every signed
  write it took until it could no longer apply, so the same write handed out again under another id is refused.
- **Not wired yet:** the app polls writes only inside the sync, which phone-keyed accounts do not run yet. The checks
  are in place for when that sync passes the phone's own grants as `PhoneWriteTrust`; until then writes queued for a
  phone-keyed account wait and expire after 14 days.
- **The client libraries** (PR 12g). `GET /api/v1/me` gives the account's `userId`, which the signature covers. The .NET
  client (`ClientSigningKey`, `VitalStreamClientOptions.SigningKey`) and the TypeScript client (`ClientSigningKey`,
  `signingKey` option) make a signing key, give its public key in base64 for the web form and print its eight words under
  `api-signer`; with a key set, `WriteAsync`/`write` send `signedAtMs` and `signature`, and `DeleteSampleAsync`/
  `deleteSample` send the two headers, signed over the idempotency key the server gives a deletion (`delete:<uuid>`). A
  value that is not finite is refused before anything is sent. Both check `vs1/client-write.json`, signing each accepted
  entry to the published bytes (Ed25519 signatures are deterministic there). **Residual:** the server still sees a write's value while it seals it to the
  phone; a client that sealed it to the phone itself would need the phone's key, vouched for by the manifest.

**While paused.** A reader reads nothing (no group in force). A webhook sends nothing and keeps its cursor, so what is
stored meanwhile waits for it; nobody but the phone resumes it (the owner's and a management key's resume answer
`Refused`). A webhook still paused 7 days after the move is stopped by the webhook worker's hourly sweep, with a
`WebhookStopped` notice; its waiting deliveries go. A new one can be made on the web and approved on the phone (above).

**Re-approval.** `GET /sync/v1/credential-grants` (the phone's device auth; 404 while the server holds the keys) lists the
live readers and webhook keys: id, name, `reader` or `webhook`, the groups a grant must cover, the receiver key (whose
eight words the owner compares with the client tool), the webhook's URL, `pausedAt`, `approvedAt`, `expiresAt`. The
phone signs a **credential grant** and lists it in the next change 0 manifest, then posts
`{credentialId, grant, wraps: [{wrapId, group, groupEpoch, enc, ciphertext}]}` to `POST /sync/v1/credential-grants`.

The grant has the layout of a browser grant ([web-reading.md](web-reading.md)): `canon("VS1", "key-grant", 2, user_id,
grant_id, "credential", "read", key_epoch, receiver_public_key, groups, credential_id, issued_at_ms, expires_at_ms)`,
signed by the identity key, at most 366 days long. A browser grant reader refuses it as malformed, and the reverse.
Vector: `vs1/credential-grant.json`.

The server takes it under the account's row lock against the pin of the newest manifest the anchor vouches for (503
otherwise), and refuses with 409 and a reason, storing nothing, unless: the credential is live, re-approvable and as this
server wrote it (`unknown_credential`, `credential`); its webhook is not stopped (`stopped`); the grant verifies (the
browser grant's reasons); it names this credential and its stored receiver key (`other_credential`); its key epoch and
group epochs are the manifest's (`key_epoch`, `group_epoch`); its groups are the webhook's exactly, or some of the
reader's (`groups`); the manifest lists it (`not_listed`); one wrap per group (`wraps`). Then the credential's grant and
wraps are replaced (wraps at the manifest's key epoch, which sealed reads give the client to open them), its pause is
lifted, and a webhook the owner did not pause becomes active and sends what queued. The same approval again is accepted.

**Every read and delivery checks it.** `CredentialGrantAccess` checks the grant as the intake does, every time: the newest
vouched manifest lists it, it verifies (so it has not expired), names the credential and its receiver key, and its key
epoch and group epochs are that manifest's. Only then does it make the reader the grant's wraps are served to; sealed
reads serve them to no other (`SealedReader.CheckedCredentialGrant` is internal and called only there), so API reads,
webhook deliveries and manual redeliveries all pass the check. A grant the phone drops from its manifest ends at once.
Clients still accept the new keys only after checking the handover (old identity key's signature, owner's confirmation in
the client tool); that is the clients' part, later.

**After a phone key change.** A grant is for one key epoch. When the intake stores a phone manifest with a newer key epoch
(a change 3 or 4), every credential whose grant is older is paused again in the same transaction, with the reason
`KeyChange` (`pause_reason`; the move's is `Move`), and its webhook set to `Paused`: the 7 days start then, as at the move.
The owner's API access and webhooks pages say "Waiting for your phone" with the reason and, for a webhook, the day it
stops; the phone's list says `pausedFor: key-change`; the phone re-approves it on the same screen as after the move.

**On the phone.** Under Sync diagnostics, "API keys and webhooks" lists the keys the server names
(`CredentialReapproval.list`): name, kind, what it asks to read, why it waits (`move`, `key-change`, `ended-by-phone`).
The server's list is only a request; the phone holds against a server that lies about it:

- **The words decide which key.** The client tools print their key's eight words (`ReceiverKey.Words`, `words()`,
  `receiver.py words`; fingerprint role `api-receiver`, vector `vs1/receiver-words.json`). The phone asks the owner to
  type all eight back, in order (`CredentialWordsCheck`), and approves nothing without that, nor when the key's words
  cannot be made. Fewer words would not do: a server that can try keys offline matches three of eight words in about
  2^39 tries and could retry until the places it was asked for came up. **A key the server put in place of the
  client's, or a credential the owner never made, is caught only by this check:** the phone has no other way to know
  which key is the client's.
- **Groups and end.** The phone shows plainly what a grant reads and until when (`proposal`). A first grant after the
  move reads what the key asks for of the groups the manifest lists, until the key's own expiry, at most 366 days; an
  expiry the phone cannot read, or one already past, is refused, never guessed. The phone keeps the grants it signed and
  the server took (`PhoneCredentialGrants`, beside the slot); while its newest manifest lists its last one for the key,
  a new grant reads no more groups and ends no later than it, unless the owner adds groups or a later end on the separate
  "Add" screen. The earlier grant comes from the phone's own record, never from the server's answer; when the server's
  list carries a grant for the key that is not that one, nothing is approved. The server refuses a grant that ends after
  the credential does (`lifetime`).
- **Only the chosen groups are opened.** Face ID's context opens RK, the identity key and the keys of the chosen groups
  only (`PhoneRootKeyStore.heldKeys`, each checked against the public key the manifest lists), and is invalidated after.
- **One listing per key.** The grant goes into the next change 0 in place of the key's earlier grant, not beside it.
  Before signing, the grant and wraps are kept beside the slot: a retry after a lost upload sends that same grant once the
  manifest lists it, and signs nothing new. When the server refuses the upload (409 or another 4xx), the phone drops
  the grant for good, says why, and keeps its id so that "Stop this key" can still take it out of the manifest.
- **Stopping a key.** "Stop this key" signs a change 0 without its grant. The intake pauses every credential whose grant
  the newest manifest no longer lists (`EndedByPhone`, with its webhook and the 7 days), so a dropped grant never ends
  silently; the phone can approve it again later.

## Setup: a new account gets phone keys from the start

Status: the only setup. A new account never has a passphrase, and the server never holds a key of its own for it. The
passphrase setup is removed, and so are the server-made keys of accounts made with it ("Off server keys" below).

**The flow.**

1. *Web.* A new person creates a passkey (with an invite code, unless public sign-up is on). The account starts in state
   `awaiting_phone`, and the anchor records its opt-in at creation. The page `/setup` shows the health-data consent
   (`POST /account/setup/consent`) and, once consent is given, a **setup QR** (`POST /account/setup/qr`, a passkey sign-in
   at most 10 minutes old): `vs-setup`, the shape of the recovery QR below, with a 128-bit code that works once for 15
   minutes and is stored as a hash. The page names the app (and links it, if `VitalStream:PhoneSetup:AppLink` is set) and
   polls `GET /account/setup`.
2. *Phone, scan and enrol.* The app scans the QR, shows the server for confirmation, and `POST /sync/v1/setup/enrol` makes
   it the account's phone (state `phone_paired`, a device grant of the setup kind). A new passkey is not needed on the
   phone, so this works on any server.
3. *Phone, keys.* The phone makes RK, IK and the group keys itself, signs the **genesis** manifest (the anchor holds an
   opt-in and no manifest, so it accepts one) and a **recovery seal**, and sends them with
   `POST /sync/v1/setup/complete`, one transaction. The server refuses any manifest it signed itself for such an account.
   The account becomes `ready`.
4. *Phone, kit.* The phone shows the recovery kit (the recovery code, the identity key's eight words, the key epoch and
   counter) and starts syncing. The kit is the only copy of the code; the server cannot show it again.

The web then shows the phone's model and when it enrolled, so the owner can spot a phone that is not theirs, and can reset.

**While the account is not `ready`.** The account can sign in, see `/setup`, mint a new QR, sign out, manage passkeys and
delete itself. Everything else answers `409 {"reason":"setup"}` and the pages redirect to `/setup`: devices, API keys,
webhooks, readers, invites (an owner whose setup is unfinished cannot invite yet) and reset. Sync refuses any
device that is not the setup phone.

**Resuming.** Signing in again and asking for a QR works. If a phone enrolled and then never completed (`phone_paired`
for more than 1 hour, or no live phone left), the next QR unpairs it and drops its grant first. A genesis is taken only
from the device that holds the current setup grant. On the phone, a slot with no committed genesis is thrown away on
the next scan.

**The 7-day sweeper.** An account that is not `ready` 7 days after its state last changed is deleted (the user, its
passkeys, sessions, phones with their grants and setup codes), and the anchor tombstones it. It runs hourly and only with
the flag on. The invite the account used stays used, so the owner makes a new one. An unfinished owner claim is deleted
the same way; the instance is then unclaimed again and writes a new setup token.

**Recovery.** There is no passphrase to fall back on. A lost phone is recovered with the recovery code and a second
iPhone, which enrols by a recovery QR from the web (see "Recovery" below), then the 24-hour wait. A lost kit with a
working phone is a kit renewal. If both are lost, the account is reset.

**Reset back to setup.** After a reset, the account returns to `awaiting_phone` and its next phone makes a new genesis;
the data HealthKit still holds is synced again. A `ready` account and one still `phone_paired` both go back, and their
phones are unpaired.

**Off server keys.** No account has server-made keys any more. The server-keyed code is gone, and so are its columns:
the server manifest, the identity key and its wrap, the web's context flag, and the passphrase and recovery wraps with
their pepper id. Every account's `key_authority` is `Phone`. The last server manifest of a moved account
(`superseded_manifest`) is still kept 14 days, then purged.

## Recovery: the recovery device and the freeze

**A recovery device.** When the phone is lost, the owner installs the app on another phone and opens "Recover on a new
iPhone" (`/security/new-iphone`) on the web. The page needs a passkey sign-in at most ten minutes old (not Apple) and
shows a **recovery QR** (`POST /account/recovery-device/qr`): the shape of the setup QR with type `vs-recovery`
(`{v, type, server, account, code, qsk}`, vector `vs1/recovery-qr.json`), whose code has 128 bits, works once, for 15
minutes, is stored as a hash, and ends the account's code before; 404 unless the account is ready and phone-keyed. The
app scans it, shows the server for confirmation, and `POST /sync/v1/recovery/enrol` `{code, publicKey, secretHash,
model, osVersion}` (no session, no credential) makes it a **recovery device** of the phone-keyed account; the app forms
its device credential from its own secret as at pairing. A retry with the same code and secret gets the same device; a
spent, expired or replaced code answers 403. The QR replaces a passkey sign-in inside the app, which iOS allows only for
domains listed in the app's entitlements, so never for a self-hosted server. It is recorded in the device grant file, outside Postgres, as a recovery device
(`DeviceGrant.Recovery`), so a database writer cannot widen its rights:

- it may only `GET /sync/v1/phone-manifest`, `GET /sync/v1/phone-manifest/chain`, `GET /sync/v1/recovery` and
  `GET /sync/v1/notices`; everything else answers 403;
- nothing is ever sealed to it, it takes no writes and no push (`DeviceGrants.Allows` is false for it);
- it signs in for a week from when it was added, whatever its credential says;
- one at a time (409 while one is in use, and the code stays usable); 403 for an account whose server holds the keys.

Adding one writes the notice `RecoveryDeviceAdded`, which the web and the old phone see.

**The recovery seal.** `GET /sync/v1/recovery` gives `{recoveryId, keyEpoch, identityPublicKey, sealed, manifest, seals}`:
RK sealed under the recovery code for the key epoch of the newest manifest the anchor vouches for, as the move stored it;
that manifest (signed bytes); and that epoch's keys sealed under RK (`{target, groupEpoch, publicKey, sealed}`: the
identity key, every group key, the history keys). Only the code opens RK, and only RK the keys; the server opens none.
Only the account's recovery device and its pinned phone may read it (403 for any other device). No copy of the seal is
kept outside the server: the kit holds the code, the eight words of the identity key, and the key epoch and counter of
the manifest at the move or the last new code. The seal's context names the account, the recovery id, the key epoch and
the identity key, so a swapped seal or manifest does not open; the two numbers stop a server from serving an older
manifest to sign on, and a recovery without them is refused.

**The freeze.** After a passkey sign-in at most ten minutes old, `POST /account/phone-keys/freeze` (the Security page,
"Freeze the phone keys") records in the anchor that nothing changes the phone or its identity key for 72 hours; freezing
again only lengthens it. Meanwhile the manifest intake refuses any run whose newest pin has another identity key or
another phone (`409 {"reason":"Frozen"}`), also from the phone itself; change 0 manifests still go through. It writes
the notice `PhoneKeysFrozen`. **A freeze does not stop a recovery:** what stops one is below. Nor does it stop a
stolen phone from syncing: the owner unpairs it on the Phones page (below).

**Unpairing from the web.** `DELETE /account/devices/{id}` (the Phones page) needs a passkey sign-in at most ten minutes
old. Every check runs under the account's lock, which a recovery request takes too.

- **Any phone but the one that holds the keys** is unpaired at once (204): its credential stops and the notice
  `DeviceUnpaired` is written.
- **The phone that holds the keys** (the one the vouched pin names; every phone while the server cannot vouch for the
  account's phone keys) is **held**: 202 `{dueAt}`, 24 hours later, recorded in the anchor file with the device and the
  time, so the database alone neither shortens the wait nor makes one up. A repeat answers the same `dueAt`. Meanwhile
  the phone keeps syncing, and **it may refuse**: `DELETE /sync/v1/unpairing` from that phone ends it (404 from any
  other device, or when none waits); the app asks for Face ID or the passcode first ("Keep this iPhone paired" in
  Notices), as for its other key actions. When the 24 hours are over the worker unpairs it, unless it was refused (while
  a reset or deletion waits, the unpairing waits for it). The
  notices `PhoneUnpairRequested`, `PhoneUnpairRefused` and `PhoneUnpairDone` tell the owner on the web and the phone; the
  web's notice feed and the Phones page show `phoneUnpairDueAt`, and the phone's own feed shows it only to the phone
  concerned. A stolen passkey alone therefore cannot cut the owner off from their keys: the phone sees the notice and
  refuses. A thief who can unlock the phone can refuse too, and can also cancel any recovery the owner starts (see
  below): against someone holding the unlocked phone, neither gets through.
- **One waits at a time.** While a recovery waits, the phone that holds the keys is not held (409
  `{"reason":"recovery_pending"}`), and while a held unpairing waits, a recovery request is refused
  (`unpair_pending`), as is a second held unpairing (409 `unpair_pending`; one is never replaced). The owner who wants both cancels the one that waits: the phone refuses its unpairing, or the
  recovery is cancelled.
- **A device a recovery waits from** is not unpaired from the web (409 `recovery_pending`): it stays paired, and the
  recovery is cancelled instead, on the phone or under the web's one cancel ("Freeze the phone keys"). Otherwise an
  unpairing on the web would get round that one-cancel limit. If such a device is unpaired another way (its secret
  reused, say), the recovery is not carried out when due: a recovery whose device is no longer paired is dropped with
  `RecoveryStale`, and no other phone is unpaired for it.

The phone's own `DELETE /sync/v1/device` still unpairs it at once, and ends a held unpairing of it (as a reset does).

**Who may change the keys.** Outside a recovery, a run that changes the identity key or the phone (change 3 or 4) is
taken only from the pinned phone's own device (`409 {"reason":"NotThePhone"}` otherwise).

**The recovery request.** The recovery device opens the recovery seal with the code **on the phone**, RK opens the old
identity key, and the device signs a **change 4**: key epoch + 1, new identity key cross-signed by the old one, itself as
the only phone (its device id, new sealing and upload keys), every group at a higher epoch with a new key. The code never
leaves the phone. As proof that it holds it, the device sends a MAC bound to that change 4:
`proof = HMAC-SHA256(key = verifier, canon("VS1", "recovery-proof", 2, account, recovery id, SHA-256(change 4)))`, where
the verifier is `HKDF-SHA256(code, info = canon("VS1", "recovery-verify", 2, account, recovery id))` (vector
`vs1/recovery-verifier.json`, `proofs`). The server checks it with the verifier it already stores and keeps nothing more.
A database reader who has the verifier can make such a MAC, but not the change 4: that needs the old identity key,
which only RK opens, and RK only the code.

`POST /sync/v1/recovery` `{manifest, proof, seals, recovery}` is refused with 409 and a reason, storing nothing, unless the
device is a recovery device (`not_recovery_device`), no recovery is blocked (`blocked`, below), no held unpairing of
the phone waits (`unpair_pending`, above), the change 4 follows the
newest manifest the anchor vouches for (the shared verifier's reasons), is a change 4 (`change`) naming that device as
the phone (`phone`), the proof matches the verifier stored for the current key epoch (`code`), and the seals fit
(`seals`). One recovery waits at a time (`pending`); the same request again answers the same `dueAt`. Every start writes
the notice `RecoveryRequested`, which the web and the old phone see.

**The wait, and what stops it.** The request is held for **24 hours** (`phone_recoveries`); the anchor records the SHA-256
of the whole stored request (change 4, proof, seals, new recovery seal and verifier), the recovery device and the time,
so the database alone can neither shorten the wait nor change what is carried out. It is stopped by:

- **the pinned phone**: `DELETE /sync/v1/recovery` cancels it, and then no recovery may start for **seven days** (unless a
  new kit made without the code waits: below). A new recovery code comes only with a new kit, under its rules (with the
  current code at once, without it after 24 hours, never while frozen); the separate code rotation of earlier versions is
  gone, because the phone alone could replace the code at once, even while frozen, and then pass any proof with it;
- **the recovery device that asked**, withdrawing its own request (`DELETE /sync/v1/recovery`), with no block;
- **the owner on the web** after a passkey sign-in at most ten minutes old: `DELETE /account/recovery` cancels it, and
  `DELETE /account/recovery-device` unpairs the recovery device and cancels what it asked (both on the "Freeze the phone
  keys" page). **Once:** the web may cancel one recovery (or remove a recovery device that has one waiting); the next one
  only the pinned phone can stop (403 on the web), until the pinned phone cancels a recovery, gives a new code, or a
  recovery is carried out. Otherwise a stolen passkey could hold the owner's recovery back for good. Every web cancel
  writes `RecoveryCancelledOnWeb`, which the phone sees, telling the owner to act if it was not them.

  **What a stolen passkey can still do.** With no recovery waiting, the web's limit does not apply: a passkey holder can
  remove recovery devices again and again, and can register a recovery device of their own to hold the one-at-a-time
  place (for a week, or until removed). Neither opens a key (a recovery still needs the code), but together they can delay
  the owner's recovery for as long as they hold the passkey. Every addition writes `RecoveryDeviceAdded`, which the web
  and the phone show. How the owner gets out:

  - **The phone still works:** it cancels any recovery the attacker starts (then none may start for seven days) and gives
    the account a new recovery code, which makes a leaked code useless.
  - **The phone is lost:** the owner replaces the passkey (below): adds a new one, removes the stolen one, and then
    removes the stranger's recovery device on the "Freeze the phone keys" page. A web session ends at most 12 hours after
    its sign-in (60 minutes idle), so the attacker is out once the stolen passkey no longer signs in.

**A new phone** (the old one still works). The new phone scans the recovery QR and becomes the account's recovery device
(as above: restricted rights, one at a time, a week); there it picks "move from it" instead of entering the kit. It shows a QR code (`PhoneHandoffOffer`: `{v, type: "vs-phone-handoff",
server, account, device, upload, key}`) with its device id, its new upload public key and a one-time X25519 key, and under
it eight words of a fingerprint over all of it (`SHA-256(canon("VS1", "phone-handoff-words", 2, server, account, device,
upload key, one-time key))`), so a photographed code copied with another one-time key, or anything else changed, shows
other words. The old phone (Settings,
"Move the keys to a new iPhone") scans it and shows the same words, which the owner compares on both phones; it takes
the target only from the QR code, never from the server. After Face ID it seals **only its upload key** to the one-time
key (HPKE, info `canon("VS1", "phone-handoff-seal", 2, account, handoff id, new device id, new upload key)`; only the
holder of the one-time private key, the new phone, opens it, and the handoff id binds it to this handoff):
the new phone opens the identity key and the group keys itself, with the owner's recovery code, as in a recovery, so no
other key leaves the old phone. It signs the handoff with its upload key: `canon("VS1", "phone-handoff", 2, account, handoff id, new device id, new
upload key, SHA-256(canon(enc, ciphertext)), atMs)`, within five minutes of the server's clock (vector
`vs1/phone-handoff.json`). `POST /sync/v1/handoff` `{handoffId, toDeviceId, toUploadKey, enc, ciphertext, atMs,
signature}` from the pinned phone keeps it for that recovery device for 15 minutes, in memory, the newest replacing the
one before (403 from any other device, for a device that is not the account's recovery device, or without a valid
signature; the notice `PhoneKeysHandedOver`, so the web sees it). `GET /sync/v1/handoff` gives `{handoffId, enc,
ciphertext}` to that device only; the server opens nothing.

The new phone makes new keys and signs a change 3 naming itself as the only phone with the upload key from its QR code,
cross-signed by the old identity key (opened with the code) and co-signed with the old upload key it was handed, which
must be the one the pin lists. **The owner confirms the
change with the recovery kit:** the new phone asks for the current code and both numbers, opens nothing with them, and
sends a proof of its own kind, bound to the handoff: `HMAC-SHA256(key = verifier, canon("VS1", "phone-change-proof", 2,
account, recovery id, handoff id, SHA-256(change 3)))` with the verifier derived from the code (vector
`vs1/recovery-verifier.json`, `phone_change_proofs`); a recovery's proof never passes for it. A stolen phone with
its passcode and a stolen passkey are not enough. `POST /sync/v1/handoff/change` `{handoffId, manifest, proof, seals,
recovery}` from the new phone takes the change through the manifest intake (not while frozen; the shared verifier checks
the co-signature against the pinned upload key, `BadCoSignature` otherwise). Under the account's lock it is refused,
storing nothing, unless the handoff named is the one waiting for this device (`no_handoff`; a change made for an earlier
handoff is not taken with a later one), no new kit waits (`kit_pending`), the change is co-signed and names only that device (`not_cosigned`) with the
handed upload key (`not_handed_phone`), no recovery waits (`recovery_waiting`), the proof matches the verifier of the
current key epoch (`code`), and the seals fit a new key epoch (`seals`). Only then, in the same transaction, are the seals
stored, the recovery seals of earlier epochs deleted, the new device made the phone and every other device unpaired,
with the notice `PhoneReplaced`; the handoff ends once that has committed. The new phone shows its new kit before it sends (code, words and
both numbers, two groups typed back). Once the server answers that the old phone is unpaired (only that answer counts: a
404 or a missing head proves nothing, a rolled-back or hostile server gives those too), the old phone archives its slot
(kept as `.archived`, never read again), on "Check" or whenever the app learns it was unpaired. As it handed its key over
itself (a marker written after the handoff), it also deletes RK's file, the identity, group and history keys and the
Secure Enclave key, so a phone passed on with its passcode reads no history. Without that marker (unpaired on the web,
say) the keys stay and only the slot is archived. Every device asks the owner to confirm such a change 3.

**The web after the move** (D43). The server holds no passphrase and no key of a phone-keyed account: the move deletes
every wrap, and there is no unlock any more. What needs the server's keys answers `409 {"reason":"phone_keys"}` or
refuses, and the pages that offered it (Replace keys, Use the recovery code) say the keys are on the phone; Location and
device data shows whether the phone turned it on (it is turned on in the app, see "Adding a group"). Every step-up is a
passkey sign-in at most ten minutes old: marking a notice read, cancelling a
reset or a deletion, and every sensitive action the web still offers. Data is read only through a browser the phone approved. The server's own last manifest is kept
14 days after the move (`SupersededManifest`), then deleted by the hourly purge; the wraps already went at the move, so a
way back within those 14 days is only the backup restore (`docs/restore.md`). Still open: an export for a phone-keyed
account (the recovery kit would open it), and re-syncing the history under the new keys, which needs sync with keys on
the phone.

**Leaving a recovery.** "Leave this recovery" deletes the pairing only when this phone itself can tell that
nothing was sent (`RecoveryLeaveCase`). It is decided when the owner taps, without a server, for the account the QR named:

- **Nothing sent:** there is neither a slot nor a key file, or the slot opens, nothing waits in it and its confirmed manifest
  names another phone. A key file of that manifest's key epoch rules it out: then this iPhone is that phone, enrolled again
  under a new device id. So does an archived slot that names this phone or holds a change that waited. A cancelled recovery
  therefore still counts as possibly sent: the server also confirms a cancel when it cannot rule out a takeover.
- **Possibly sent:** everything else, also a pairing without an account and a slot that does not open. It is set aside (below).
  An empty slot alone proves nothing: a handoff is confirmed in the slot before the pairing is saved, so a phone whose save
  failed may be the only holder of the keys.
- **Neither**, while the key store cannot be used at the moment (a locked phone).

One lock (`RecoveryTurns`) covers every look, request, takeover, cancel and leaving. Steps wait for each other; leaving is
refused while one runs, and a step that waited behind the end of the recovery sends nothing. A server that names another
account than the QR did changes nothing here.

**A send without an answer** (`PhoneSendFailure`). Only a refusal, or a connection that was never made, proves that a sent
change of keys did not arrive. After anything else the app says that it may have arrived and that both kits must be kept,
offers to send the same bytes again, and offers to leave, which then sets the recovery aside. After a restart it says the same,
unless the server's yes was noted: no read of the server tells a recovery device whether its recovery waits.

**Setting a recovery aside** (`RecoveryParking`). When something may have been sent, the recovery is set aside instead: its
keys stay on the phone and the app is free for another server. After Face ID:

1. The pairing record, the device key, the secret, the pending secret with its acknowledgement, and the raw bytes of the slot
   and the key file go into one file `<id>.parked` in the slot folder, sealed with the slot key under the context
   `canon("VS1", "phone-parked", id)`. It is written whole, opened again and compared. This is the commit: whatever fails
   before it changes nothing.
2. The pairing is deleted, then the other credentials, but only if they still are the ones in the file.
3. The active slot and key file are removed if the file holds the same bytes, and archived otherwise.

*Continuing* works from the first screen only, with no pairing and no code's enrolment open. If this phone holds another
active key file of that account, the owner is asked first. After a yes it is sealed, with its slot, as a parked file of its
own without credentials, and then removed. The app cannot use such keys: they are listed, only the recovery kit that belongs
to them opens their data, and they can only be deleted. An active slot without a key file is archived. Then the slot, the key
file and the credentials come back, the pairing last, and the parked file goes. Several recoveries may be set aside, also of
one account; of one device only the newest copy counts, as the server takes only its secrets. Only the owner deletes one,
with Face ID; older copies of the same device go first.

*Repair.* Before the app reads its pairing at launch, it looks at every parked file:

| The phone is | What happens |
|---|---|
| paired as the same device | The active state counts, its secrets above all. A missing file is restored, the parked file goes |
| not paired | Credentials go if the stored device key is the parked one, and active files if a parked file holds the same bytes. Others stay |
| paired as another device | Nothing |

A parked file that does not open is shown and never deleted by the app. If the slot key is lost for good, nothing can be
sealed: the raw files are archived and the pairing is deleted.

**Limits.** The server lets a recovery device ask for 7 days, and a phone that took over for 30 days after its last request.
A recovery continued later than that needs a new recovery QR code; if it was carried out, only the new kit opens the keys.
Deleting the app deletes the parked files too. After a noted handover any 401 deletes the handed-over keys here, also one from
a proxy in front of the server; the new iPhone or the kit still opens the data. Turning the passcode off probably destroys the Secure Enclave key
that wraps RK, and with it the keys (inferred from the key's protection, not tested).

**A cancelled change that was carried out after all.** The look also checks the changes in archived slots that name this
phone and are newer than what the active slot confirmed. If the server names one of them as the account's head, its key file and its slot become the active ones again (what is
active then is archived), and the change is confirmed as usual.

**Nothing is written over.** A slot or key file (`.keys`) of an earlier attempt that a new one replaces is first kept as
`<file>.<ms>-<id>.archived`. The Secure Enclave key that wraps RK (`rk.key`) is shared by all accounts on the phone, so it is
deleted only with the last key file that needs it, archived ones included. An account's archived keys go with its active
ones after a handoff.

**After a handoff, an unpairing deletes the old phone's keys**, those of this account's recoveries that were set aside or
archived on it included. The signal is the server's "unpaired" after a handoff was started, not a confirmation by the new
phone: this phone cannot tell the two apart. The marker names the key epoch that was handed over: only keys up to it are deleted, so an abandoned
handoff never costs keys this phone gets later. (A marker of an earlier version names none and deletes nothing: the keys
then stay, sealed, until they are handed over again or the app is deleted.) The marker is written only after the server clearly took the handover. Without a clear answer, or when it cannot be
written, the keys stay, also after a sign-out: keeping keys too long is better than deleting ones nobody received. The signal
counts whichever request gets it (a sync, a cancel, changing the server), but only a 401 after this phone's secrets were
refused; a phone that the owner unpairs here deletes nothing. At the signal the marker is renamed to
`.handed-over-due`, which needs no free storage, and the keys are deleted even if that fails. What could not be deleted
stays due, and every launch goes on with it. A damaged key file opens nothing: it is left, and keeps no other from being
deleted. Once the old phone handed its key to a new phone (the
marker), any "unpaired" answer the app sees deletes its keys, also if the move then failed (the new phone never sent its
change, or the server refused it) and the phone was unpaired for another reason, on the web say. Then no phone holds the
keys, and the recovery kit is the backstop: a recovery to any phone, or the new phone finishing the move with the kit's
proof while the handoff lasts.

**Passkeys.** The Security page's "Passkeys" lists the account's working passkeys (`GET /account/passkeys`: when each was
added and the start of its credential id). Adding one (`POST /account/passkeys/start`, then `POST /account/passkeys`; its
ceremony is of its own kind, so it never creates an account and a sign-up ceremony never adds a passkey) and removing one
need a **passkey** sign-in at most ten minutes old: sessions record how they signed in and with which passkey, and an
Apple sign-in, or a session from before that was recorded, does not count (403). The last working passkey is never
removed (409).

- **The phone decides.** The web cannot remove passkeys (`403 {"reason":"phone"}`), so a
  stolen passkey cannot remove the owner's. The pinned phone lists them (`GET /sync/v1/passkeys`) and removes any but the
  last one (`POST /sync/v1/passkeys/{id}/removal` `{atMs, signature}`), after Face ID in the app (Settings, Passkeys);
  any other device gets 403. The removal carries an Ed25519 signature of the pinned phone's upload key (which Face ID
  opens) over `canon("VS1", "passkey-removal", 2, account, passkey, atMs)`, signed within five minutes of the server's
  clock (vector `vs1/passkey-removal.json`), so a copied device token alone removes nothing.
  A thief who adds a passkey is shown on the phone, which removes it.

A removal is recorded in the anchor file before the row is deleted, so the removed passkey signs nobody in even if its
row comes back from a backup or a database writer; every session it signed in ends at once,
and a session row of it put back later resumes nothing. At the move to phone keys every session that records no passkey
(Apple sign-ins, and sessions from before sessions recorded it) ends, so that on a phone-keyed account every session can
be ended by removing its passkey. The
anchor forgets a removal 400 days after it once the row is gone from the database: a restore of a backup older than that
could bring the passkey back. Should the removal fail after the anchor recorded it, the notice is written on its own.
Every change writes the notice `PasskeyAdded` or `PasskeyRemoved`. The phone shows these, and the recovery and kit
notices, as new until it dismissed them itself, whatever the web marked read.

Any other device gets 403. Cancelling writes `RecoveryCancelled`.

**Carrying it out.** Every minute `RecoveryWorker` takes the recoveries whose 24 hours the anchor counts as over. The
change 4 goes through the manifest intake (as a recovery: past a freeze), under the account's lock; in that transaction
the request is read again and must still be the one the anchor recorded, from that device, and its proof must still
match the current verifier. A cancel committed first wins (the request is gone), and a rotated code fails the proof.
Only then are the new seals stored, the recovery device made the phone (with a new credential lifetime) and every other
phone unpaired; the device grant file follows the commit (below). Credentials whose grants were for the old key
epoch are paused as after any key change. Whatever no longer fits is dropped with the notice `RecoveryStale`.

**The commit decides** (a recovery and a move to a new phone alike). Before it nothing outside the database changes but the
anchor's proposal: whatever fails or is cancelled, the old phone works on and the new one keeps a recovery device's rights.
Once the account's lock is held, a caller that goes away stops nothing. A commit that throws is looked up: it took effect,
and the takeover goes on, or it did not, and the anchor forgets the proposal.

After the commit `TakeoverSettlement` writes the device grant file once: the new phone becomes an ordinary phone and every
other phone of the account goes, both or neither. The anchor keeps the phone beside each manifest, so this needs nothing from
the database and can be asked again at any time. If it is interrupted, the old phone is already unpaired by its row and the
new one still restricted; the next request of any of the account's phones finishes it, or the recovery worker within a
minute. The new phone may send its handoff change again (200), and a removal on the web or a late cancel does not touch it.

**A proposal nobody could look up** stays in the anchor: the server stopped between the proposal and the commit, or the
database could not be asked after a commit that failed. The database's head, once the anchor vouches for it, says whether it
took effect. If it did not, the proposal ends with the next accepted manifest, the owner's cancel, removal of the recovery
device or freeze on the web, or the old phone's cancel; each looks under the account's lock first, so one that did take
effect is never dropped, and none ends while the head is not vouched for. **Residual:** until then a database writer who also
has the signed change can complete that takeover by writing its rows. Its owner had proven and waited for it (or handed the
keys over), so this is a takeover that was due, not one of the writer's choosing. And while such a proposal is open and the
database's head is not vouched for, nobody can tell which phone is the account's: every device but the recovery device gets
503, not 401, since a phone that hears it was unpaired deletes its keys.

**The owner on the web, whatever pin the database holds.** A cancel always ends the recovery. While a proposal is open and no
head is vouched for it cannot end that proposal, though, and says so: the page asks the owner to remove the recovery device as
well, and `DELETE /account/recovery` answers 200 `{"reason": "takeover_open"}` instead of 204. The removal goes by the device
grant file, so a device whose row someone hid is removed too, and without its grant it can neither sign in nor be made the
phone, even if a database writer completes the takeover later. That writer can then still leave the account without a working
phone; the recovery kit is the way back.

**On the recovering phone** (`PhoneRecoveryFlow`, VitalStreamKit). With the recovery QR's code the app makes itself the
recovery device (`DeviceEnroller.enrollRecovery`: its own key and secret, stored first, as at pairing; its pairing record
keeps the account and the queue-signing key's fingerprint the QR named, and is marked as waiting for the recovery). `prepare` takes the code and the two numbers from the kit (both required): it reads the recovery seal, and the code opens RK
only under a context that names the account, the recovery id, the key epoch and the identity key, so a server that swaps
any of them is caught there; the manifest must then pass as at first use (that identity key, at least the minimums), and
every key RK opens must be the one its seal and the manifest name. It makes new keys and a new recovery code, and the
old identity key signs its part of the change 4 at once, so it is not kept. `request` takes the owner's typed groups of
the new code, signs the change 4 on the account's slot (based on the opened manifest), stores the new RK under the
Secure Enclave key and sends the change 4 with the proof; `cancel` withdraws it and, once the server says so, archives the signed change 4; `settle` confirms it once the server
names it as the account's manifest for this phone, and answers false until the server carried it out (while it waits,
and when it was cancelled or overtaken). The move screen shows the two numbers with the code and the words; the screen
for a new code (with the kit-lost rotation) will too.

**The recovery screens** (the app). On a new iPhone the first screen offers "Scan the recovery QR code"; the scanned
recovery QR shows the server and its key's words for confirmation (and says when the code is for another server than
the chosen one), then `PairingStore.confirmRecovery` makes the app the recovery device, and the app stays one after a restart (`PairingState.recovering`)
until it holds the account's keys. The recovery screen asks the server where things stand (`PhoneRecoveryFlow.stage`): the owner
enters the code and both numbers, writes down the new kit (code, words, numbers) and types two groups back, confirms
the date, and the change 4 goes out; the screen then waits, with "Check now" and "Cancel the recovery" (which also archives
the signed change 4), until the server carries it out. A recovery device the server no longer knows (removed on
the web, or its week over) stays one here until the owner leaves the recovery: that answer may also come from a stranger who
took over the address. After a 401 the app asks that server again only when the owner taps, after a restart too, and stops
waiting for a handoff. The account is taken from the seal's manifest, which the code opens only
under that account.

**From the recovery device to an ordinary phone.** On the server the takeover itself does it, for a recovery and a
handoff alike (`OnlyPhone`): the device grant file records the device as an ordinary phone, so the restricted rights and
the week end with it. On the phone, `PairingStore.finishRecovery` does it once the slot's confirmed manifest names this
phone: the pairing record loses its mark, the app is paired, after a restart too, and syncs under its own manifest after
the owner allowed Health. The recovery screen asks for it whenever it looks (`PairingStore.lookAtRecovery`: at launch, on
"Check now" and "Try again", when the app comes back to the foreground, after the handoff screen closes); while a recovery
waits, and after a cancel, nothing changes. The slot is asked first, so a confirmed takeover needs no connection. When the
server or the key store cannot be asked, the screen says why: this iPhone is offline, the server does not answer (with the
time of its last answer), it answers with an error, or it does not know this iPhone (401, 403). None of these ends the
recovery; each offers "Try again" and "Leave this recovery". A cancel the server answers with
"nothing waits" (404) keeps the signed change: that answer proves nothing. Earlier versions left such a phone as the
recovery device, with neither the account nor the queue-signing key in its record: it takes the account from the seal's
manifest and pins, once, the queue-signing key the server names, only when the server serves it beside the very manifest
this phone signed and confirmed. **Accepted residual, for phones paired by those versions only:** the QR comes through the
owner's browser and the owner sees its key's words, while this trusts the phone's own connection once. Someone in the middle
of that connection could pin their own key; the sync with the real server then stops (`queueSigningKeyChanged`) until the
phone is paired again. They could not write to Health: a write also needs the signature of a client this phone granted.

**A new kit** (the recovery kit is lost or seen by someone). On the phone that holds the keys, "Lost the recovery kit?
Make a new one" asks for Face ID, opens every key of the current epoch (`PhoneRootKeyStore.allKeys`) and makes a change 4
with a new identity key, new group keys, a new RK and a new recovery code; the phone stays the same
(`PhoneKitRenewal`). The owner writes down the new kit (code, words, and the new key epoch and counter) and types two
groups back; then the phone signs the change 4 and sends it with the new epoch's seals and recovery seal to
`POST /sync/v1/phone-manifest/kit`.

- **With the current code** (the kit was seen, not lost): the request carries the owner's proof of it over the change 4,
  the same proof as a recovery's. The server takes it at once, in one transaction of the manifest intake, with its rules
  (only from the pinned phone, refused while frozen), checks the proof against the verifier of the epoch it leaves
  (`409 {"reason":"code"}`) and that the seals fit a new key epoch (`seals`), deletes the recovery seals of earlier
  epochs, so the old kit's code opens nothing the server keeps (backups aside), and writes `RecoveryKitRenewed`.
- **Without it** (the kit is really lost): the change waits **24 hours** (`202 {"dueAt"}`), stored like a waiting
  recovery (`phone_kit_renewals`, its hash and time in the anchor), announced on the web and the phone
  (`KitRenewalRequested`). Otherwise a thief with the phone, its passcode and a passkey could make a kit of their own and
  then move the keys with it. Meanwhile the old recovery seals stay valid, a move to a new phone is refused
  (`kit_pending`), a recovery started with the old code cancels it (`KitRenewalCancelled`), and the pinned phone can
  cancel it (`DELETE /sync/v1/phone-manifest/kit`; `GET` there tells the phone what waits). Once due, the recovery
  worker takes it through the manifest intake under the account's lock, with its rules; a request that no longer fits
  is dropped with `KitRenewalStale`. While it waits, the phone signs nothing else (credential approvals stop with
  `newKitWaiting`). A recovery with the old code is allowed even within the seven days after the phone cancelled one, so
  the owner's kit can always stop a new kit someone else asked for.

  **If the phone may be stolen** (a `KitRenewalRequested` the owner did not ask for): freeze the phone keys on the web
  (a fresh passkey sign-in), which stops the new kit being carried out, then recover with the kit on another phone,
  which cancels it and moves the keys there after its own wait.

**A waiting recovery goes first:** while one waits, a new kit is refused (`409 {"reason":"recovery_waiting"}`); the
owner cancels it on the phone (the new-kit screen offers this; it also blocks new recoveries for a week), then makes the
new kit. The check runs under the account's lock, so a new kit never ends a recovery. A change of keys never goes
through the plain manifest upload: `POST /sync/v1/phone-manifest` refuses any new key epoch (`409 {"reason":"KeyEpoch"}`),
so the server never trusts an identity key whose seals it does not hold; keys change only through the move, the
recovery and the new-kit endpoint, each with its seals.

On the phone, the new keys are stored as **pending**, beside the current ones, before the change is sent
(`PhoneRootKeyStore.storePending`). Once the server took it they become the phone's keys and the change is confirmed.
Only a definite refusal (400, 403, 409, 422, which come before the intake stores anything) sets the change and its
pending keys aside. Anything else (a 5xx, which may come after the commit, 429, a timeout, no answer) leaves it to the
server's head (`PhoneKeyChangeSettlement`): the head names the change, so the pending keys are
promoted; it names another manifest, so the change is set aside; no answer, so the change waits with its pending keys
while the current keys keep working. A waiting change of keys is never sent through the plain upload; the next new kit,
the next credential approval and the app's settings check settle it first, after a restart too. Data read with the old keys before
stays readable to whoever had them; new data is sealed to the new group keys.

## Sync under phone keys

The plan's parts S1 to S4 (accepted 2026-12-09): phone-keyed accounts sync (S1 server, S2 phone), then their history is
uploaded again under the new keys (S3, before any real account moves), and the web and phone show where that stands (S4).

**Uploads (S1).** The server's manifest and group keys are gone after the move, so `POST /sync/v1/batches` on a
phone-keyed account is checked against the newest phone manifest the anchor vouches for (`PhoneKeyedUploads`), under
the account lock: the batch must come from the phone that manifest pins (403 otherwise), at its key epoch, for a group it
lists at that group's epoch (409 otherwise, as for stale keys). When the stored manifest is not the one the anchor
vouches for, nothing is taken (503). A data key must name a group key row (a foreign key in the database); the move
left the server's rows with their public keys only, and on the first upload at a phone epoch the server adds the row
from the vouched manifest's public key, again with no private half. A stored row at that epoch with another public key
takes nothing (409). The server cannot check what the data key is sealed to; a batch sealed to a wrong
key is only unreadable, as before.

**Context data under phone keys** (S2a). The web's context switch has no say on a phone-keyed account: the newest phone
manifest the anchor vouches for decides (`ContextSwitch.ReadAsync`), on when it lists both context groups, unvouched when
there is none. Uploads, API reads and webhooks all ask there, so context data the phone lists stays readable by those it
was granted to. Unvouched lets a context batch through the switch on purpose: `PhoneKeyedUploads` then refuses it as
unanchored (503); the two are changed together.

**A freeze does not stop uploads.** The freeze stops key changes; the freeze page tells the owner to unpair a phone they
think is stolen, and an unpaired device uploads nothing.

**The unvouched 503 carries no `Retry-After`.** It means the stored manifest is not the one the anchor vouches for (a
restore or a database writer), which waiting does not fix: the phone shows it as needing attention and does not retry it
on its own (S2b).

**The phone's sync under phone keys** (S2b). When this phone holds a slot for the account (`<user>.slot` in its slot
folder; looked for without opening the store, so a phone without one never makes a Secure Enclave key for it), a sync
uses `PhoneSyncKeySource` instead of the server's manifest: the newest manifest the server confirmed, from that slot,
gives the account, key epoch and listed group keys that batches are sealed under, and its grants (`PhoneWriteTrust`)
are what writes are checked with (12f's `ClientWriteCheck`). The pin must name this phone (otherwise the sync stops as
not allowed). Only the queue-signing key comes from the server (`GET /sync/v1/phone-manifest`), and only when its
fingerprint is the one pinned at pairing. A change still waiting for the server's confirmation makes the sync wait (the
server's head is still the base). The account comes from the pairing record (the setup or recovery QR named it), or, on a
phone paired the old way and moved, from the server pin stored then.

**History re-sync, server** (S3a; D43 item 2). After the move, what was stored before is still under the server's old
epochs, which no client grant covers. The phone uploads its history again under each group's current epoch:

- **Sealed again in place.** On a phone-keyed account, a sample the account holds live under an older epoch of the same
  group, with the same type, start, end and source as uploaded, is not refused as taken: the upload seals it again (same
  id, the batch's new data key and ciphertext, this phone as uploader). A changed data key gives the row a new change
  number (the stamping trigger now also restamps on a data key change), so readers fetch it again. A deleted sample, or
  one whose metadata differs, stays refused. A retried batch answers with the same counts.
- **Status.** `GET /sync/v1/history`, for the pinned phone only (403 otherwise), gives the key epoch and, per group the
  vouched manifest lists, its epoch, its live samples still under older epochs (`olderSamples`) and its newest change
  number (`highWaterSeq`). 404 for an account whose server holds the keys; 503 when unvouched.
- **Retirement, bound to what the phone saw.** Once the phone has uploaded a group's history again, it reads the status
  and signs `canon("VS1", "history-retire", 3, user_id, retirement_id, group, group_epoch, key_epoch, count,
  high_water_seq, at_ms)` with its upload key (vector `vs1/history-retire.json`), posting those fields and the signature
  to `POST /sync/v1/history/retire`. Under the account lock the server refuses: another device (403); a key or group
  epoch the manifest does not list (409 `stale_epoch`); a signature that does not verify within five minutes (422); a
  retirement id seen before (409 `used`); and a count or newest change number that is no longer what was signed (409
  `changed`), so a sample sealed again, uploaded or deleted since keeps everything. Then it deletes exactly those samples,
  marking them with the retirement's id instead of a delete request: no phone's delete cap counts them and no device
  restore revives them. The retirement is recorded (`history_retirements`) and the owner gets a `HistoryRetired` notice.
- **Restore.** `GET /account/history/retirements` lists the retirements still within the undo window, and the web's
  Security page links to them ("Retired history", `/security/history`), as the `HistoryRetired` notice says.
  `POST /account/history/retirements/{id}/restore` (the owner, with a passkey sign-in at most ten
  minutes old) brings back exactly that retirement's samples, all or none. It refuses with 409
  and a reason, recording nothing: `restored` (done before), `expired` (outside the undo window) or `purged` (any of its
  samples' payload already purged, so no half comes back). After the window, retired samples are purged as any others.
- **The phone's part** (S3c). Once per key epoch, a phone-keyed sync first reads the server's count of older records
  per group (`GET /sync/v1/history`; without it the re-sync waits for the next sync), then starts a full re-scan: every
  anchor goes, and the whole history is uploaded again under that epoch's keys. The server's answer to each batch says
  how many of its samples it sealed again in place (`resealed`); the phone keeps that per group with how many records
  Health gave per type (`SyncState.resync`).
- **What it offers to delete, per group** (`HistoryOffer`). Only a group whose history was read to its end under this
  epoch in a run that left none of it out (no type timed out, the server refused none of it, its context data not
  paused), with no series of it waiting to be read again, with records read of every type the server still holds older
  records from other sources of (`olderTypes`), reaching back at least to the oldest start the server reports for that
  type: with reading not allowed, Health still gives back what this app wrote, so only other sources count, and a
  permission taken away midway leaves the older pages empty. Nothing read means nothing offered, and the screen says to
  check the permission. And the server count must be exactly the start count less this phone's reseals. Otherwise the screen says why: still reading, nothing read of some types, or both numbers when they
  differ. Nothing is deleted without "Delete them" and Face ID; the phone then signs exactly the count and newest change
  number it showed, a 409 means they changed, and a retired number other than the one shown is reported. "Keep them"
  dismisses the group for this key epoch: the records stay on the server under the old keys, which only the phone's kept
  history keys open (there is no export for a phone-keyed account yet).
- **Progress** (S4). The phone's Sync diagnostics show per group whether its history is still being read, waits for some
  series, or was read in full, with how many records from before the move it sent again (`GroupResyncStage`). The web's
  Retired history page counts per group the records under the phone's newest keys and those still from before
  (`PhoneHistory.ProgressAsync`). The batch that seals a group's last record from before again leaves the notice
  `HistoryResealed`, once.
- **What the signature does and does not do.** The upload key's signature stops anyone but the phone's owner from
  triggering a retirement: not the server's operator, not a copied device token. It does not protect availability against
  the server: the server holds the database and can delete any record anyway. The count check against this phone's own
  reseals is a consistency check (a lost reseal count, Health deletions during the re-scan or a confused server all make
  the phone offer nothing), not a security control.
- **Residual:** a retirement deletes what the phone no longer has in Health (pruned, or from another phone before the
  move). The restore and the notice are the owner's way back; the phone says so before it signs (S3b, S4).

**The phone and the unvouched 503.** A 503 without `Retry-After` is its own error (`APIError.unvouched`, stop
`unvouched`, "Needs attention"): not retried by the uploader, not resumed by itself, and counted among the stops that
concern the keys. A busy server always sends `Retry-After`. A proxy's 503 without one (during a deploy, say) shows the
same until the next sync.
Everything else about a batch (idempotency by device and batch id, refused duplicate samples, budgets) is unchanged.
Deletes and write polling never depended on the server's manifest and work unchanged. The phone reads its own manifest
from `GET /sync/v1/phone-manifest`.

## RK on the phone

RK is sealed to a P-256 key in the Secure Enclave whose use needs Face ID, Touch ID or the passcode
(`PhoneRootKeyStore`), the same seal as the slot files with the context `canon("VS1", "phone-rk", account, key epoch)`.
The Secure Enclave key is kept only as its wrapped form, written once, in the slot folder (left out of backups), as is
the sealed RK: no Keychain item. Sealing needs no prompt; opening asks the owner. Beside it the move's key seals (already
under RK) and the phone's sealing and upload keys, under a key derived from RK
(`HKDF-SHA256(RK, info = "VS1 phone-own-keys" ‖ account)`, ChaCha20-Poly1305). Only this phone reads any of it, so it
needs no shared vector.

## What an attacker with the database can do

They can read and change every row, but hold neither the server's secrets nor the phone's keys.

| Try | Result |
|---|---|
| Read a private key | Fails: locked under RK, or RK under a 160-bit code |
| Move a locked key to another account, epoch or group | Fails: the context differs |
| Make a manifest in either format | Fails: needs the IK |
| Give a new pin an old-format manifest | Refused: downgrade |
| Give an old pin a new manifest | Today's code refuses it as malformed. Handover code accepts only the old IK's signature, and asks the owner |
| Replay, reorder or skip manifests | Refused: counter and hash chain |
| Reuse a signature from another format, account or change | Fails: label and contents differ |
| Serve an old state to someone with no pin | Refused if below the minimums; changes after the kit's date can be hidden |
| Swap a group key | Fails: the IK signs the list |
| Withhold or delete rows | Works: sync stops |
| See names, times, counts and public keys | Works: accepted |
| Insert fake samples sealed to a public group key | Works, as today; signed uploads fix it later |

**An attacker who also captured the old IK** (the running server had it) can sign old manifests, and a rival handover for
a phone that has not moved yet. That is why a handover always needs the owner, and why other phones pair again by QR.

## The server

### The move

Accounts with server-held keys moved to phone keys through this server until moves were removed: the owner started a
move on the web, the phone took the server's keys ("The server's keys at the move"), sent its change 2 with seals, and
the server switched the account in one transaction. No new move starts any more. What earlier moves left stays: the
anchor still reads a recorded move (`MovedAtCounter`: `GET /sync/v1/manifest` answers 410, the chain starts after the
last server manifest, a change 2 proposed but not yet committed still completes the move), and the history re-sync (S3)
reads the records sealed under the server's keys again.

**A lost reply.** If the answer to the change 2 does not arrive, or the app stops before it, the phone asks
`GET /sync/v1/phone-move/head`: the account's newest phone manifest (counter and hash), only for the phone the keys moved
to and only one the anchor vouches for; 404 otherwise. If that is its change 2, the phone confirms its slot; the app asks
again whenever it shows the entry. A change 2 that never took effect (the server still serves its own manifest) is set
aside before the next move starts, never a slot of phone keys.

**Residual: the server's list of epochs.** The phone checks every epoch the server lists, and refuses a record of an
epoch not listed, but it cannot know from the server manifest which older epochs hold data: the manifest lists only
each group's newest key. A server that leaves an epoch out of the list leaves that epoch's history seal unchecked. The
server held those keys anyway; a wrong key there loses that epoch's data, not secrecy.

`/sync/v1/phone-manifest` answers phone-keyed accounts, which every account is. `GET /sync/v1/manifest` answers 410
for every account. A new account's opt-in to phone keys is recorded in the anchor file too, and only while nothing is
anchored for the account.

### `GET`: the newest manifest, or a signed "no manifest"

| Database | Anchor | Answer |
|---|---|---|
| A manifest made by the server | | 409: the move to phone keys comes with the recovery path |
| Phone-signed manifests and a pin | Vouches for the newest one and the pin | 200, that manifest with a freshness statement |
| No manifest | The opt-in, recorded while nothing was anchored | 200, signed "no manifest" |
| No manifest | A reset took the keys at the committed manifest | 200, signed "no manifest" |
| Anything else | A manifest in either format, proposed or committed; no entry; a deleted account; a lost or unchecked file | 503 |

An account the anchor has no entry for never gets the "no manifest" answer. The anchor records an account only once it
first checks it, so a database writer could otherwise remove the manifest of an account not checked since the anchor
file began.

The "no manifest" answer is `{"manifest": null, "issuedAtMs": t, "signature": s, "queueSigningKey": k}`, with `s` the queue-signing key's
Ed25519 signature over `canon("VS1", "no-manifest", 2, account, t, challenge)`. The phone asks with
`?challenge=` (32 random bytes, base64url without padding); the answer is given only with one (400 without, or with a
malformed one), so a recorded answer cannot be replayed to a phone. It is valid only for that phone's own challenge and
while `t` lies within five minutes of the verifier's clock, either way. A carried-out reset records, in the anchor, the counter of the manifest committed at that
moment; any manifest proposed later, in either format, ends the answer. With a manifest, `signature` is the freshness
statement `canon("VS1", "sync-fresh", account, SHA-256(manifest), t)`, as for server-made manifests. Both answers carry
`queueSigningKey`, the key's public key, for a phone that pinned only its fingerprint at pairing and checks it against
that before the signature.

### `POST`: phone-signed manifests

The body is `{"manifests": [base64, …]}`, oldest first, at most 17. Under the account's row lock, the server reads the
newest stored manifest and pin, and goes on only if the anchor vouches for both. It checks each manifest in turn with the
shared verifier against the pin. Without a pin, the first one must be the account's genesis (change 1, counter 1, key
epoch 1), with the identity key taken on first use. A manifest the server stores byte for byte is skipped, so the phone
may send the same bytes again. The new manifests and the new pin are written in one transaction. The new head is
proposed in the anchor before the commit and confirmed after. Checking that the anchor still holds "no manifest" and
proposing a genesis happen under one anchor lock, so two genesis requests cannot both pass.

| Answer | When |
|---|---|
| 200 `{"counter", "hash"}` | Stored or already stored: the newest manifest, which confirms every one before it |
| 400 | No manifests, or more than 17 |
| 409 `{"reason"}` | A manifest breaks a rule (the verifier's reason: `Rollback` for a second genesis or other content at a known counter, `Gap`, …), or `seals` for a group the run lists newly without its seal stored (below); nothing of the request is stored |
| 429 | More than 32 new manifests for the account in 24 hours |
| 503 | The anchor does not vouch for what the database holds |

A change for cause carries the owner's agreement in the phone's signature, so the server stores it without asking again.

A first request whose commit failed after the anchor recorded its genesis as proposed may be sent again with the same
bytes: the same genesis (the same counter, hash and pin hash) is taken, any other one is not. **For the phone:** a genesis
retry must resend the genesis alone, byte-identical, never with manifests signed after it; a run that started with a
genesis and ended with a correction is resent as the same run, byte-identical. Anything else names another head than the
one the anchor holds, and gets 503 until the recovery path. A reset clears an opt-in that was used (a manifest was
anchored), so a genesis after such a reset needs an opt-in recorded after it; an opt-in never used stays, and so does one
of an account the reset sends back to setup (see Reset). Only the newest stored manifest is served, since only it
is vouched for by the anchor; older ones only through the chain below.

### Adding a group: `POST /phone-manifest/seals` first

A change 0 may list a group the pin does not (context data: `location` and `device`, which the genesis leaves out). The
server must then hold that key's seal under RK at the pin's key epoch, or a recovery, a new phone and the next kit could
never open it: the intake refuses a run in which any manifest lists a group (name, epoch, key) the stored pin did not,
unless a `key-seal` of exactly that target, group epoch and public key is stored at the key epoch (`409 {"reason":"seals"}`).
Every manifest of the run counts, not only the newest: a run that lists a group with one key and later with another would
otherwise anchor the first key without a seal.
So the phone sends the seals before the manifest:

`POST /sync/v1/phone-manifest/seals` `{"seals": [{target, groupEpoch, publicKey, sealed}, …]}`, at most 8, one per group.
Each is a known group name (not `identity`), group epoch ≥ 1, a 32-byte public key and an 80-byte seal (400 otherwise).
Only the pinned phone may send them (403; a recovery device never may). Under the account's lock, each must name a group
the pin does not list, at an epoch and key the next manifest may list (`409 {"reason":"listed"}` otherwise): an epoch
above the group's last listed one with a key the pin never saw (the phone takes the next one), or the very key the pin
last listed it with in this key epoch. A seal replaces any earlier unlisted seal of that group at that epoch or above (an earlier try), never a history
key: a stored seal of the very same key at that epoch is kept as it is, since the server cannot check sealed bytes. 204 when stored; 404 for an account whose keys the server holds; 503 when the anchor does not vouch for the head.

Sending the seals first means any later send of the change 0, by whichever flow, finds them, also after a lost reply.
A seal sent and never listed stays opaque on the server: the recovery seal read (`GET /sync/v1/recovery`) serves a
group's seals only up to the epoch the pin last listed it at, so a recovery or a new phone never takes a key on that no
manifest listed. History stays: the seals of a group a change 0 dropped are still served, so its stored data stays
readable after a recovery.
Once listed, the key is in every seal set the server serves at that key epoch, and every later plan (a grant's change 0,
a new kit, a recovery, a move to a new phone) copies the listed groups. The server's context switch (`ContextSwitch`)
follows the anchored manifest, so listing both context groups turns context data on for uploads, webhooks and API reads.

**No new key for a listed group.** The seals endpoint refuses a group the pin lists, so a change 0 cannot give a listed
group a new key: the intake would refuse it for want of the seal. A listed group gets a new key only with a new kit, which gives every
group one. The phone never asks for that in a change 0 today; allowing it needs the endpoint to take the seal of a
listed group's next epoch.

**What the server cannot check.** The server checks a seal's shape, its target, group epoch and public key, but it cannot
open it: it never holds RK. A phone that sends bytes that are no real seal of that key under RK gets its change 0 taken;
only a recovery or a new phone finds out, when the seal does not open.

**No dropping.** A change 0 may also leave a group out, but a reader or webhook grant is in force only while the
manifest lists every group it names, so dropping a context group would end every such grant at once. The phone never
drops one: turning context data off on the phone stops recording only (see [context data](context-data.md)).

### `GET /chain?after=N`: older manifests

A reader that is behind (a phone that lost manifests, a client catching up) asks for the manifests after counter `N`:
`{"manifests": [base64, …], "headCounter": n}`, oldest first, at most 32; a reader further behind asks again after the
last one. The server serves only rows on the chain that ends in the head the anchor vouches for: walking back from that
head, each row must hash to field 8 of the one after it and carry its own counter and account. A row a database writer
changed, inserted or removed breaks the walk, and nothing past it is served (503). Readers check every manifest against
their own pin again, and the newest against `GET`'s freshness statement. With no manifest yet the answer is an empty list
and head counter 0, but only where `GET` would give the signed "no manifest"; 400 without `after` or with a negative one;
404 and 409 as for `GET`.

### Reset

An account whose phone holds the keys can be reset like any other (`POST /account/reset` after a fresh sign-in; the
phone can cancel it within the 72 hours). The reset's transaction also deletes the account's phone-signed manifests, its
pin and its browser readers (requests, grants and their wraps); the account stays one whose phone holds the keys. Once it
committed, the anchor forgets the phone chain and its proposals and records the keys as gone, as for server-made keys. So
a chain put back into the database is never vouched for again (503), and `GET` gives the signed "no manifest". The reset
also clears the opt-in: a new genesis needs an opt-in recorded after it. A ready account goes back to `awaiting_phone`
instead (phone and kit lost), its state
time set to the reset. It was ready once (`first_ready_at`), so the 7-day sweep of unfinished setups never deletes it.
Its phones are unpaired in the same step and their grants withdrawn right after, and the anchor keeps its opt-in (or records one at the reset), so no server manifest is ever taken for it.
`/setup` then shows a new setup QR, and the phone that scans it makes a new genesis as at first setup. An account that opted in at creation and never
anchored a manifest keeps its opt-in through a reset, so it can still enrol its first phone and never takes a server
manifest. A due time set in the database alone never resets
an account whose anchor holds a phone chain; that needs a request anchored through this server, as for server-made keys.

**Correction runs.** The server splits the manifests it does not store yet exactly as the phone splits its waiting list
(shared vector `vs1/manifest-segments.json`): a time correction ends a segment that holds every manifest since the
previous correction, and every manifest after the last correction is a segment of its own. So `[F2, C3, G4]` is one run
and one good manifest, and `[F1, C1, F2, C2]` two runs. Each segment is checked in order against the pin the one before
left: a run as a whole by the correction rules (Rule 2), a single manifest by the ordinary rules. All of them are stored in
one transaction, and nothing is if any segment fails. A run may also start with the account's genesis, under the same
conditions as a single genesis (the anchor holds no manifest and an opt-in is recorded). The phone signs a correction
only after its owner saw the run and agreed, so the server takes that signature as the agreement. A future-dated manifest
outside a run gets `ClockAhead`; a run the correction rules refuse gets their reason, such as `BadCorrection`.

**Two clocks.** Whether a manifest in a run is future-dated is measured against the correction's own time, so every
verifier decides it the same way, whatever its clock. `ClockAhead` is measured against the clock of the one checking: on
the server, the server's. So the server takes a manifest up to a day ahead of its own clock as on time, and a later
correction may still re-date it, if it is more than a day after that correction. Every verifier does the same: a
manifest once accepted as on time can be re-dated by a later correction.

## Test vectors

A third implementation writes both files. Each refused manifest names its reason.

- `vs1/phone-manifest.json`: `uv run --no-project --with cryptography python test/vectors/tools/phone_keys.py`
- `vs1/key-seal.json`: `uv run --no-project --with cryptography python test/vectors/tools/key_seal.py`
- `vs1/no-manifest.json`: `uv run --no-project --with cryptography python test/vectors/tools/no_manifest.py`
- `vs1/key-handoff.json`: `uv run --no-project --with cryptography python test/vectors/tools/key_handoff.py`. The server
  seals it byte for byte (C#); the phone opens it and refuses each refused one for its reason. HPKE comes from
  `test/vectors/tools/hpke.py`, written from RFC 9180 and checked against the device seal in `vs1/wraps.json`.
- `vs1/move-qr.json`: `uv run --no-project --with cryptography python test/vectors/tools/move_qr.py`. The server writes
  the first accepted payload byte for byte; the phone reads every accepted one and refuses every refused one.
- `vs1/recovery-verifier.json`: `uv run --no-project --with cryptography python test/vectors/tools/recovery_verifier.py`
- `vs1/phone-pin.json`: `uv run --no-project --with cryptography python test/vectors/tools/phone_pin.py`. The pin as
  bytes, the same in the phone's slot file and in the server's store; each refused encoding names its reason.
- `vs1/credential-grant.json`: `uv run --no-project --with cryptography python test/vectors/tools/credential_grant.py`.
  The C# tests verify, read back and sign each accepted entry and refuse each refused one; the browser grant reader
  refuses every one; the phone (Swift) does the same and checks the receiver key's eight words.
- `vs1/manifest-segments.json`: `uv run --no-project --with cryptography python test/vectors/tools/manifest_segments.py`.
  How waiting manifests split into runs and single steps; the phone and the server both check it.
