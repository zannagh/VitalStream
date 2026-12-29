# Test vectors

Shared with other implementations of suite VS1, chiefly the iOS app. Each JSON file states its encoding in
`description`. `rfc9180/` holds the RFC 9180 suite vector; `vs1/` holds the VS1 encodings, data keys, sample payloads,
key wraps, key manifests, write-queue items and fingerprint words.

## Upload units (`upload-units.json`)

Not part of suite VS1: for each writable quantity type, the unit of the write catalogue and the unit the phone stores
an uploaded sample in. The data page shows the stored one. Tests on both sides check the file.

## Value column (`value-column.json`)

Not part of suite VS1: what the data page's value and stored-content columns, its times and its type names show, written
by `test/vectors/tools/value_column.mjs`. The server's pages are the reference: the C# tests check every entry against
them, and the browser's port (`wwwroot/js/sealed`) is tested against the same file.

## Chart buckets (`series-buckets.json`)

Not part of suite VS1: how a chart's points are summed up into at most 600 buckets, written by
`test/vectors/tools/series_buckets.mjs` (run with Node 24, which reads the TypeScript source). The server's
`SeriesBucketing` is the reference; the browser reader's Worker must give the same width and buckets, to the bit.

## Context lines (`context-lines.json`)

Not part of suite VS1: the location page's times, day ranges and timeline rows in several time zones, written by
`test/vectors/tools/context_lines.mjs`. The server's pages are the reference; the browser's port (`wwwroot/js/sealed`)
is tested against the same file.

## Context routes (`context-routes.json`)

Not part of suite VS1: the location page's workout routes (series, assembly, thinning, workout labels, paths, hidden
points and timeline rows) for made-up records, written by `test/vectors/tools/context_routes.mjs`. The server's pages
are the reference; the browser's port (`wwwroot/js/sealed/routes.js` and `workouts.js`) is tested against the same file.

## Hourly summaries (`vs1/hourly-summary.json`)

The phone's sealed hourly summaries for long charts (docs/web-reading.md): the exact payload texts the phone writes for
given hours, and texts a reader refuses as a whole, with the reason. Written by `test/vectors/tools/hourly_summary.mjs`
with hand-written expectations; checked by the browser's reader (`web/reader/test/summary.test.ts`) and the phone's writer
(`ios/VitalStreamKit/Tests/VitalStreamKitTests/Summaries/HourlySummaryTests.swift`, the written texts byte for byte).

## Context locations (`vs1/context-location.json`)

The exact plaintext the phone seals for each location source, padded to 448 bytes, with its type and group, and the
title and text the web pages show for it. The Swift tests build each payload and compare bytes; the C# tests read each
one back.

## Fingerprint words (`vs1/fingerprint-words.json`)

At first pairing the web page and the phone show the identity key's fingerprint as eight words, which the person
compares. Word `i` is number `u32_be(fingerprint[4i..4i+3]) mod 7776` (from 0) of the EFF large wordlist the server
embeds. Every implementation must give the vector's words.

## Signed "no manifest" (`vs1/no-manifest.json`)

The queue-signing key's statement that the server holds no manifest for an account, written by
`test/vectors/tools/no_manifest.py`. The C# tests sign and verify each accepted entry; the Swift tests verify. Every
refused entry must fail. Each statement answers the phone's own 32-byte challenge.

## Server keys at the move (`vs1/key-handoff.json`)

The old identity key and every group key sealed to the phone's one-time key at the move to phone keys, written by
`test/vectors/tools/key_handoff.py` (HPKE from `hpke.py`). C# seals it byte for byte with the vector's ephemeral key;
Swift opens it and refuses each refused entry for its reason.

## Move QR (`vs1/move-qr.json`)

The QR the web page shows to move an account to phone keys, written by `test/vectors/tools/move_qr.py`. The C# builder
writes the first accepted payload byte for byte; Swift reads every accepted one and refuses every refused one.

## Setup QR (`vs1/setup-qr.json`)

The QR the web page shows at setup to enrol the account's first phone, written by `test/vectors/tools/setup_qr.py`. The
C# builder writes the first accepted payload byte for byte, and also the one with a port; the phone's reader must read
every accepted one and refuse every refused one.

## Recovery QR (`vs1/recovery-qr.json`)

The QR the web page shows to make a new iPhone the account's recovery device, written by
`test/vectors/tools/recovery_qr.py`. The shape of the setup QR with type `vs-recovery`; checked the same way.

## Recovery verifier (`vs1/recovery-verifier.json`)

What the server keeps instead of the recovery code, written by `test/vectors/tools/recovery_verifier.py`. C# and Swift
derive each verifier; codes of another length are refused.

`proofs`: a recovering phone's proof that it holds the code, bound to its change 4: `HMAC-SHA256(key = verifier,
canon("VS1", "recovery-proof", 2, user_id, recovery_id, SHA-256(manifest)))`. The phone (Swift) makes it from the code; the
server (C#) checks it with the verifier. The code itself never leaves the phone.

## Phone manifest pins (`vs1/phone-pin.json`)

The pin of the last accepted phone-signed manifest as bytes, written by `test/vectors/tools/phone_pin.py`: what the
phone's slot file holds and the server will store. Pins are described as in `vs1/phone-manifest.json`. Both languages
encode each accepted pin to the given bytes and read it back; every refused encoding must fail to read, since a reader
encodes what it read again and refuses any difference.

## Browser grants (`vs1/browser-grant.json`)

A grant the identity key signs for one browser reader key, written by `test/vectors/tools/browser_grant.py` (format in
`docs/web-reading.md`). The C# tests verify, read back and sign each accepted entry; the TypeScript client's tests verify
and read back each one. Every refused entry must fail with its reason, checked in the same order in both.

## Credential grants (`vs1/credential-grant.json`)

The grant the identity key signs to re-approve an API reader or webhook key after the move to phone keys, written by
`test/vectors/tools/credential_grant.py` (format in `docs/phone-keys.md`): a browser grant's layout with kind
`"credential"` and the credential id in field 10. The C# tests verify, read back and sign each accepted entry, refuse each
refused one for its reason, and check that the browser grant reader refuses every accepted one; the phone does the same.
`receiver_words` are the receiver key's eight words with the fingerprint role `api-receiver`, checked in C# and Swift.
The access field is `"read"`, or `"write"` for a write client's grant, which then names the client's Ed25519 signing
key in the key field; any other access, or a write grant with an unacceptable Ed25519 key, is malformed.

## Client writes (`vs1/client-write.json`)

A write client's own Ed25519 signature over a write it asks for, on an account whose phone holds the keys, written by
`test/vectors/tools/client_write.py` (format in `docs/phone-keys.md`). `accepted` holds a create, a create with negative
zero, no unit and a cycle start, and a deletion, each with its message and signature; `refused` holds signatures made
for another value, type, credential, account, time, key or sample. The C# tests build each message, sign it to the same
bytes and verify it; the phone and the client libraries check the same file when they sign or verify.

## Receiver words (`vs1/receiver-words.json`)

An API reader's or webhook's receiver key with its eight words (fingerprint role `api-receiver`), written by
`test/vectors/tools/receiver_words.py`. The .NET and TypeScript clients print them for their own key (`ReceiverKey.Words`,
`ReceiverKey.words()`), as do the snippets (`receiver.py words`, `receiver.mjs words`, `WebhookReceiver.Words`); the
server and the phone compute the same, so the owner can compare them before the phone approves the key.

## Browser reader request signing (`vs1/reader-auth.json`)

The key a browser reader signs each sealed read with, derived from its 32-byte secret, and the MAC of several requests,
written by `test/vectors/tools/reader_auth.py` (format in `docs/web-reading.md`). The C# tests derive, sign and verify
each; the TypeScript client's tests derive the key with WebCrypto and sign each request to the same MAC. Every refused
entry's MAC must not verify for its own fields, in both languages.

## Browser approval QR (`vs1/browser-qr.json`)

The QR a browser shows so the phone can approve it, and its key's eight words, written by
`test/vectors/tools/browser_qr.py` (format in `docs/web-reading.md`). The Swift tests read every accepted payload and
refuse every refused one; the Swift and C# tests give the published fingerprint and words. The browser's approval page
will build it.

## Browser approval, end to end (`vs1/browser-approval-roundtrip.json`)

One approval as the phone sends it, for the browser's side: the signed grant, the change 0 manifest that lists it and two
group keys sealed to the browser, with the browser's private key and the expected group private keys. **All keys are
made-up test keys.** Written once with the phone's Swift code; HPKE is randomised, so the Swift test checks the file by
verifying and opening it with that code, not by writing it again.

## Manifest segments (`vs1/manifest-segments.json`)

How a list of phone-signed manifests splits into the steps every verifier checks, written by
`test/vectors/tools/manifest_segments.py`: a time correction ends a segment holding every manifest since the previous
correction, and every manifest after the last correction is a segment of its own. The phone splits its waiting list and
the server a request this way; both test suites check every case.

## Write-queue items (`vs1/write-item.json`)

The vector fixes the signed message and the signature. The rules below are what the phone must do with every item it
fetches; the server cannot enforce them, because someone who can write its database can hand the phone old or altered
rows (a row set back to `Pending` is handed out again with its original, valid signature).

1. **Signature.** Recompute `payload_hash = SHA-256(hpke_enc ‖ ciphertext)` from the bytes received, and verify the
   Ed25519 signature with the queue-signing key pinned at pairing over
   `canon("VS1","write-item",write_id,user_id,device_id,credential_id,op,type,tier,confirmation,payload_hash,expires_at_ms)`,
   using the phone's **own** user id and device id, never ones taken from the item. Any mismatch: reject (`bad-signature`).
2. **Expiry.** Reject an item whose `expiresAtMs` has passed by the phone's clock.
3. **Replay.** Keep the id of every item applied or declined until its `expiresAtMs` has passed, and never apply or ask
   about the same id twice. Report it again with the same outcome instead (the server answers 204).
4. **Payload matches the signed fields.** Open the payload with the device key (HPKE `info =
   canon("VS1","device",user_id,device_id,write_id)`), strip the 64-byte-bucket padding, and require `writeId`, `op` and
   `type` in the JSON to equal the signed `write_id`, `op` and `type`. A mismatch is `bad-signature`.
5. **Tiers.** Look the type up in the app's own allow-list and tier table (mirroring
   `src/VitalStream.Authentication/Writes/vs1-writable-types.json`); the app's table wins. Reject a type it does not
   allow, an item whose `tier` or `confirmation` is weaker than the table's, and any blocked type (`not-allowed`).
   Check the value, unit and times against the table too, and require `cycleStart` (the number 0 or 1) exactly for
   the types the table marks `needsCycleStart`, and 0 for the values in `neverStartsCycle`.
6. **Confirmation.** `every`: always ask (notification, Face ID or passcode, then a screen with value, unit, time and
   consumer name). `first_use`: ask unless the app itself recorded a confirmed write of this credential and type.
   `auto` is only a hint: the app's own first-use record decides.
7. **Deletes.** Before deleting, check the target sample's metadata: `VitalStreamCredential` must equal the item's
   credential id and `HKMetadataKeySyncIdentifier` must be a write id this app applied; otherwise `target-mismatch`.

## Passkey removal (`vs1/passkey-removal.json`)

The pinned phone's removal of a passkey (`POST /sync/v1/passkeys/{id}/removal`): an Ed25519 signature with the phone's
upload key over `canon("VS1", "passkey-removal", 2, user_id, passkey_id, at_ms)`. `accepted` holds the message and a
signature; `refused` holds signatures made for another passkey, another account, another time or by another key, each
presented for the base values. The phone (Swift) builds the message and signs (CryptoKit's signatures differ each time,
so Swift checks the message and that both signatures verify); the server (C#) checks the signature against the pinned
upload key and a five-minute window around its clock.

## History retirement (`vs1/history-retire.json`)

The pinned phone's word that it uploaded a group's history again under the group's current epoch
(`POST /sync/v1/history/retire`): an Ed25519 signature with its upload key over
`canon("VS1", "history-retire", 3, user_id, retirement_id, group, group_epoch, key_epoch, count, high_water_seq, at_ms)`:
the retirement's own id (taken once), and exactly what the phone saw (samples left under older epochs, the group's
newest change number). `accepted` holds the message and a signature; `refused` holds signatures made for another group,
epoch, retirement, key epoch, count, high-water mark, account, time or key. The server (C#) checks it against the
pinned upload key and a five-minute window; the phone (Swift) builds the same message and checks the published
signatures (CryptoKit's own signatures differ each time).

## Phone handoff (`vs1/phone-handoff.json`)

The pinned phone's handoff of its keys to a new phone (`POST /sync/v1/handoff`): an Ed25519 signature with its upload key
over `canon("VS1", "phone-handoff", 2, user_id, handoff_id, to_device_id, to_upload_key, SHA-256(canon(enc, ciphertext)),
at_ms)`. `accepted` holds the message and a signature; `refused` holds signatures made for another handoff, device, upload
key, sealed keys, or by another key, each presented for the base values. Swift builds the message and checks that both
signatures verify; C# checks the signature against the pinned upload key and a five-minute window.

`phone_change_proofs` (in `vs1/recovery-verifier.json`): the owner's proof of the code for a move to a new phone,
`HMAC-SHA256(key = verifier, canon("VS1", "phone-change-proof", 2, user_id, recovery_id, handoff_id, SHA-256(manifest)))`.
Its own label: it never equals the recovery proof of the same manifest, and it names the handoff.
