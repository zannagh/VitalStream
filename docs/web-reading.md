# Reading in the browser with phone-held keys

Status: the grant format below is fixed, and the server (C#) and the TypeScript client read and check it. Nothing makes,
stores or serves a grant yet, and no account uses one. Accounts whose keys the server holds keep reading through the
passphrase, exactly as before.

Once the phone holds an account's keys ([phone-keys.md](phone-keys.md)), the server cannot open records for the web pages
any more. Instead a browser makes its own X25519 key, the phone approves it, and the phone wraps the chosen group keys to
it. The server only passes sealed records on, as the API does.

## The flow

1. The browser makes an X25519 key pair it cannot export, and asks the server for a **request id**. It sends its public key
   and the SHA-256 of a fresh 128-bit secret.
2. The page shows a QR with the request id, the account, the browser's public key and the secret, and the key's eight
   words (fingerprint role `browser-reader`).
3. The phone scans it. It takes the public key from the QR, never from the server. It shows the groups (location and routes
   unticked), the expiry (30 days by default, at most 90) and the words, and asks for Face ID.
4. The phone wraps each chosen group key to the browser key, signs a **grant**, lists it in a change 0 manifest, and sends
   both with the secret as proof.
5. The browser checks the grant against the identity key it pinned, and from then on reads sealed records under its grant.

## The grant, version 2

`signed = canon(body, signature)`; the signature is Ed25519 by the account's identity key over `body`. The manifest lists
the grant as `(grant id, SHA-256 of signed)` in field 16. `body` is `canon` of:

| # | Field | Bytes | Rule |
|---|---|---|---|
| 0 | `"VS1"` | 3 | |
| 1 | `"key-grant"` | 9 | |
| 2 | version | 8 | 2; anything else is an unknown version |
| 3 | account id | 16 | Not all zero |
| 4 | grant id | 16 | Not all zero |
| 5 | `"browser"` | 7 | The kind; no other kind exists yet |
| 6 | `"read"` | 4 | The access; no other access exists |
| 7 | key epoch | 8 | ≥ 1, the manifest's key epoch the wraps were made under |
| 8 | receiver public key | 32 | X25519, canonical and not of small order |
| 9 | groups: (name, group epoch 8), repeated | | Known names, strictly ascending, epoch ≥ 1, at least one |
| 10 | request id | 16 | Not all zero; the approval request the phone answered |
| 11 | issued at, unix ms | 8 | ≥ 1 |
| 12 | expires at, unix ms | 8 | After issued at, at most 90 days after it |

Field 9 is itself a `canon` list; its size includes the 2-byte lengths. Reading is strict: a reader encodes what it read
again and refuses any difference.

### Order of the checks

Both languages check in this order and give the same reason:

1. Encoding, label, kind, access and field rules (`malformed`), version (`unknown_version`).
2. Account (`other_account`).
3. Identity key signature (`bad_signature`).
4. Lifetime: expires after issued, at most 90 days (`bad_lifetime`).
5. Clock: issued at most a day ahead (`clock_ahead`), and not yet expired (`expired`).

The caller then matches what it expects: the browser its own grant id and public key, the server the request, the
manifest's key epoch and listed group epochs, and the grant's hash in the newest manifest.

### The wraps

Each group key is sealed to the receiver key exactly as for an API credential, with the grant id in place of the
credential id: HPKE with `info = canon("VS1", "receiver-wrap", user_id, wrap_id, grant_id, key_epoch, group, group_epoch)`.
So a sealed read answers in the API's shape (`keys` and `records`) and the TypeScript client opens it unchanged. The
browser also checks that each opened group key belongs to the public key the manifest lists for that group and epoch, so
a server cannot slip it a key of its own.

## Test vectors

`vs1/browser-grant.json`: `uv run --no-project --with cryptography python test/vectors/tools/browser_grant.py`. The C#
tests verify, read back and sign each accepted entry; the TypeScript tests verify and read back each one. Every refused
entry fails with its reason in both.
