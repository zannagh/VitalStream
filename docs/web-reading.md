# Reading in the browser with phone-held keys

Status: the grant format is fixed, and the server (C#) and the TypeScript client read and check it. The server takes
approval requests and grants, lets the owner stop a browser from the web, and serves sealed reads to a browser whose
grant is in force. No account uses a grant yet. Every endpoint below answers 404 to accounts whose keys the server holds: they keep reading
through the passphrase, exactly as before.

Once the phone holds an account's keys ([phone-keys.md](phone-keys.md)), the server cannot open records for the web pages
any more. Instead a browser makes its own X25519 key, the phone approves it, and the phone wraps the chosen group keys to
it. The server only passes sealed records on, as the API does.

## The flow

1. The browser makes an X25519 key pair it cannot export, and asks the server for a **request id**. It sends its public key
   and the SHA-256 of a fresh 128-bit secret.
2. The page shows a QR with the request id, the account, the browser's public key and the secret, and the key's eight
   words (fingerprint role `browser-reader`).
3. The phone scans it. It takes the public key from the QR, never from the server. It shows the groups (location and routes
   unticked), the expiry (30 days by default, at most 90) and the words, and asks for Face ID. The screen must make it
   unmistakable that the owner is approving **this one browser**, the one whose page shows the same eight words, and
   nothing else: no wording that reads like signing in or approving the account.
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
| 7 | key epoch | 8 | 1 to 2^53 − 1, the manifest's key epoch the wraps were made under |
| 8 | receiver public key | 32 | X25519, canonical and not of small order |
| 9 | groups: (name, group epoch 8), repeated | | Known names, strictly ascending, epoch 1 to 2^53 − 1, at least one |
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

Epochs stop at 2^53 − 1 so every language holds them exactly as a number. Since a grant may be signed up to a day ahead
of the verifier's clock and run 90 days, a verifier can honour it for up to 91 days from its own clock.

The caller then matches what it expects: the browser its own grant id and public key, the server the request, the
manifest's key epoch and listed group epochs, and the grant's hash in the newest manifest.

### The wraps

Each group key is sealed to the receiver key exactly as for an API credential, with the grant id in place of the
credential id: HPKE with `info = canon("VS1", "receiver-wrap", user_id, wrap_id, grant_id, key_epoch, group, group_epoch)`.
So a sealed read answers in the API's shape (`keys` and `records`) and the TypeScript client opens it unchanged. The
browser also checks that each opened group key belongs to the public key the manifest lists for that group and epoch, so
a server cannot slip it a key of its own.

## The server

| Endpoint | Who | Does |
|---|---|---|
| `POST /account/browser-readers/requests` | Browser, signed in with a passkey within 12 hours | `{publicKey, secretHash}` (base64) gives `{requestId, state, expiresAtMs}`. Open 15 minutes, at most 5 waiting per account (429 beyond); 400 for a key of small order |
| `GET /account/browser-readers/requests/{id}` | Browser | `pending`, `granted` with the grant id, or `expired` |
| `POST /sync/v1/browser-grants` | Phone | `{requestId, secret, grant, wraps: [{wrapId, group, groupEpoch, enc, ciphertext}]}`, after the change 0 manifest that lists the grant |
| `GET /sync/v1/browser-grants`, `GET /account/browser-readers` | Phone, devices page | The account's browser readers: id, groups, times, `stoppedAt` |
| `DELETE /account/browser-readers/{id}` | Devices page, "Forget this browser" | Stops a reader (204, also again) |

The phone's post is taken under the account's row lock, against the pin of the newest manifest the anchor vouches for
(503 otherwise). It is refused with 409 and a reason, and nothing is stored, unless: the secret hashes to the request's
and the request is open (`unknown_request`); the grant verifies (the reasons above); it answers that request for that
browser key (`other_request`); its key epoch and every group epoch are the manifest's (`key_epoch`, `group_epoch`); the
manifest lists its id and hash (`not_listed`); there is one wrap per group at its epoch (`wraps`); its ids are new
(`id_taken`, from the database's unique keys); and the account has fewer than 32 live readers, neither stopped nor
expired (`too_many`). The same grant sent again for an answered request is accepted while the reader is live, refused
as `stopped` once it was stopped or removed, and another one is `answered`. A missing field or a wrong size is 400, and
a phone that must first be confirmed after a reset gets 403, as for uploads. The owner gets a notice.

**Sweep.** Before taking a grant and before the phone's list, the server removes readers that can never read again:
expired ones, and ones the newest vouched manifest no longer lists. A reader stopped from the web stays while the
manifest still lists it, so the phone sees it and signs its removal.

**Stopping from the web** carries no proof from the phone, so it only takes rights away: the wraps are deleted, the
server serves nothing for the grant again, and a notice asks the owner to sign its removal on the phone, which sees
`stoppedAt` in its list. Only the signed grant counts for access, never the other columns.

### Sealed reads

`/account/sealed/types`, `/sync-status`, `/samples`, `/samples/{uuid}` and `/changes` answer exactly as `/api/v1` does,
in the same shape; the keys are the phone's wraps, with the grant id as `credentialId`. `/account/sealed/grant` gives
the signed grant and the newest manifest, for the browser to check against the identity key it pinned. Each request
needs the session cookie of a passkey sign-in within 12 hours (else 403) and the grant id in `X-VS-Grant` (else 400).
The server then checks, every time: the account's phone holds its keys and has that reader (else 404); the reader was
not stopped from the web, the newest manifest the anchor vouches for lists the grant's id and hash, and the grant
verifies against that manifest's identity key now, so it has not expired (else 403); 503 when the anchor does not vouch.
Only the signed grant gives the groups and key epoch. Cursors are bound to the grant and never open for a credential,
or back. Each grant has its own row budget.

**Known limits.** A reset or account deletion removes the readers with the account's rows; a reset that keeps a phone
chain leaves them, like the chain itself, until the recovery path.

## Test vectors

`vs1/browser-grant.json`: `uv run --no-project --with cryptography python test/vectors/tools/browser_grant.py`. The C#
tests verify, read back and sign each accepted entry; the TypeScript tests verify and read back each one. Every refused
entry fails with its reason in both.
