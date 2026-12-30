# Accounts

For owners and operators who want to know how sign-in, setup, reset and deletion work in detail. The keys themselves are
described in [phone keys](phone-keys.md).

## Claiming a new instance

While no owner account exists, the host writes a single-use setup token (256 bits, valid for 24 hours) to
`VitalStream:Setup:TokenFile`, readable by the service user only, and logs only the file's path. Each start replaces it,
an expired one is replaced within 5 minutes, one whose file could not be written within 30 seconds, until the instance
is claimed; then the file is deleted. Whoever presents it creates the owner account, so keep the file private and claim
the instance soon after the first start. Open the public origin in a browser, enter the token and a name, and create a
passkey: that passkey is how the owner signs in from then on.

## Passkeys

Sign-in uses WebAuthn passkeys only (no passwords). Every passkey row carries an integrity tag, `HMAC(pepper-derived
key, canon("VS1","passkey-row",id,user_id,credential_id,public_key,created_at))`, checked before a sign-in, so a passkey
row someone added or changed in the database signs nobody in. The sign count is outside the tag (it changes with every
sign-in), so someone who can write the database can blind the check that spots a cloned authenticator; a clone still
needs the authenticator's private key. Apple links carry the same kind of tag over id, user, subject and link time (see
[Sign in with Apple](apple-sign-in.md)). **Upgrading:** the first start of this version tags every existing passkey and
Apple link once, writes `row-tags-v1.done` next to the manifest anchor file, and leaves each affected account a notice;
after that, an untagged row is never tagged and stays refused. On an instance with accounts whose anchor file was
missing at start or is marked lost (a replaced data volume, where the marker may be gone rather than never written), it
tags nothing unless `VitalStream:Keys:RetagSignInRows` is set. Until that first tagging has finished (it runs in the
background), existing passkeys and Apple links cannot sign in. **The upgrade cannot tell a genuine row from one added to
the database before that first start, so after upgrading, check every account's passkeys and Apple link** and remove any
you do not recognise. The notice asks the owner to, but someone who can write the database can delete notices: the
operator's review of the passkey and Apple link lists is the real control. The relying party id is the host name of the
public origin, and only that exact origin is accepted, so a passkey made for one host name does not work on another:
choose the host name before claiming. Passkeys must be discoverable and verify the user (biometrics or device PIN).
Challenges are issued by the server and nothing is kept for a ceremony in progress: its state is sealed with a key that
lives only in the process, into a handle the page holds, and bound to a random value in the cookie `__Host-vs_ceremony`
(HttpOnly, Secure, SameSite=Strict, 2 minutes). A ceremony is accepted once, within 2 minutes, from the browser that
started it; a restart only drops ceremonies in progress.

## Instance info

`GET /auth/instance` needs no sign-in and may be cached for 5 minutes. It answers
`{"v":1,"signUp":"invite","claimable":false,"source":"https://github.com/zannagh/VitalStream","minApp":"0.1.0"}`:
`signUp` is `open` or `invite`, `claimable` is true while nobody owns the instance (claiming still takes the setup
token), and `minApp` is the oldest app version that works with this server.

## New accounts

With `VitalStream:SignUp:PublicEnabled` off (the default), an account needs an invite code from the owner: 128 random
bits, valid for 7 days, usable once, stored only as a hash and shown to the owner once. With it on, anyone can create an
account without a code: at most 10 uninvited sign-up starts per client and hour, and 50 finished uninvited sign-ups per
hour for the whole instance. Invited sign-ups never count against either. Only the owner (the account that claimed the
instance) can create invites.

## Token hashes

Session ids, the codes of setup and recovery QRs, invite codes and the setup token are stored as
`HMAC-SHA256(HKDF(pepper, info = canon("VS1","token-hash")), canon(purpose, token))`, purpose `session` or `code`, never
as a plain hash, so someone who can write the database but not read the key file cannot store a row for a token they
chose (a session, or a setup code that would enroll their own phone). Each row also carries an integrity tag under a
pepper-derived key over every column the lookup trusts: a session over its id, account, id hash, creation and expiry; a
code over its hash, purpose, account and expiry. A valid session or code of one's own moved to another account, turned
into another purpose (an invite into a setup token) or made younger fails it, and every lookup and redemption checks it.
Whether a code was used is not covered: a used row put back with its earlier tag would pass anyway, and reusing a code
needs its secret, which only its issuer has. **Upgrading to this version ends every session and voids every unused
invite and phone code** (sign in again and ask for new codes); the setup token of an unclaimed instance is issued anew
at every start anyway. Replacing the pepper has the same effect.

## Sessions

A signed-in browser holds the cookie `__Host-vs_session` (HttpOnly, Secure, SameSite=Lax, path `/`, no domain), a random
256-bit value. The server stores only its keyed hash (see [token hashes](#token-hashes)). A session ends after 12 hours,
or after 60 minutes without a request, or when it is ended at `POST /auth/logout` or `DELETE /auth/sessions/{id}`.
Sign-in always issues a new session and ends the one the browser came with. An account keeps at most 20 sessions; a new
sign-in beyond that ends the oldest.

| Endpoint | Meaning |
| --- | --- |
| `POST /auth/claim` | Starts creating the owner account with the setup token; returns passkey creation options |
| `POST /auth/signup` | Starts creating an account with an invite code, or without one where public sign-up is on |
| `POST /auth/invites` | The owner creates an invite code |
| `POST /auth/register` | Finishes creating an account with the new passkey and signs it in |
| `POST /auth/login/start`, `POST /auth/login` | Passkey sign-in |
| `GET /auth/me` | The signed-in account, or 401 |
| `GET /auth/sessions` | The account's live sessions, by handle |
| `DELETE /auth/sessions/{id}` | Ends one of the account's sessions; another account's is not found (404) |
| `POST /auth/logout` | Ends the current session |

Expired and idle sessions, and used or expired single-use tokens, are deleted every 15 minutes.

## Limits

A client is an IPv4 address, or an IPv6 /64. Each may send 30 requests per minute to `/auth`, not counting
reads with a valid session, and 300 session cookies per minute that name no live session; that limit is checked before a
cookie is looked up, and valid sessions are never charged. Each limit tracks at most 50,000 clients. As that table
fills, new IPv6 clients are counted by their /48 and then their /32; once it is full, the oldest tracked client is
forgotten to make room, and the new one is counted by its coarsest key. Like every state change, the
`/auth` endpoints need the public origin in `Origin`.

## Account setup

After the first passkey sign-in an account has no keys yet. Its phone makes them: the page `/setup` asks for the
health-data consent and shows a setup QR that the app scans, and the phone shows the recovery kit. There is no
passphrase, and the server never holds a key of the account. See
[phone keys](phone-keys.md#setup-a-new-account-gets-phone-keys-from-the-start). `GET /account/setup` returns the
setup state for the page to poll.

The consent text (`ConsentText`, [privacy](privacy.md)) says what the server stores and sees, with the operator's
details from `VitalStream:Consent`. The account records the version it agreed to. A new wording gets a new version: an
account in setup is asked again before its QR, and a ready account under phone keys sees a note on the overview that
links to `/consent`, where it agrees. Nothing else waits for it; sync goes on.

## Key changes

Keys change on the phone. The web has no passphrase change, full rotation, group rotation or recovery with the
recovery code any more.

### Reset

With both the phone and the recovery kit lost, the account can be reset. Asking needs **no key** (that is the point),
only a session whose passkey sign-in is at most 10 minutes old and the word typed out: `POST /account/reset` with
`{"confirm":"erase"}` answers 202 with the due time, 72 hours later. Until then any session of the account with a
passkey sign-in at most 10 minutes old (and any paired phone) can cancel it with `DELETE /account/reset`; an older
session or an Apple sign-in cannot. `GET /account/reset` and the notice feed show the due time, and each step leaves a
notice. When it is due, one transaction removes the account's samples (tombstones included), data keys, upload results,
queued writes, pending deletes, API credentials, unused setup and recovery codes, key wraps, group keys, phone manifests
and phone pin. The account, its passkeys, sessions and notices stay; its phones are unpaired, each with a notice, and
the account goes back to awaiting its phone. Setup then starts with a new setup QR, and the phone makes a new genesis;
**whoever signs in first after the wipe sets it up**, so a passkey held by someone else would let them claim the empty
account (residual: check the notices and your devices during the 72 hours). Nothing of the old samples or upload results
is kept, so a phone may upload the same sample UUIDs and batch ids again; they are new data.

### Account deletion

`POST /account/deletion` with `{"confirm":"delete"}` asks for the whole account to be deleted after **7 days**. It needs
a sign-in from the last 10 minutes (as for a reset), and answers 202 with the due time; asking again returns the same
time. Until then the account works as before, and a session with a passkey sign-in at most 10 minutes old (`DELETE
/account/deletion`) or an enrolled phone (`DELETE /sync/v1/deletion`) can cancel it. A key rotation or recovery does not
cancel it. `GET /account/deletion` and the notice feed (`deletionDueAt`, also on the phones' `GET /sync/v1/notices`)
show the due time, every page shows a banner, and each step leaves a notice. As for a reset, the request is recorded in
the manifest anchor as an intent before its transaction commits and confirmed after. **The anchor alone says whether and
when a deletion is due**: pages, the banner, the notice feed, the unpairing hold-back and the worker read it, and
`users.delete_due_at` is written for display only, so clearing or setting that column in the database neither stops,
hastens nor fakes a deletion. Cancelling clears the anchored request first, whatever the database says. A new request
wakes the account's phones with the usual push hint where APNs is on (at most one per phone every 20 minutes), so they
read the notice well within the grace; phones that only poll see it at their next sync. Every account cancels the same
way, also one whose phone has not made its keys yet: a fresh sign-in alone is not enough. Deleting the owner account
leaves the server without an owner: it opens its setup again at its next start, and the delete page says so. While a
deletion is pending the last enrolled phone cannot be unpaired (see [unpairing](devices.md#unpairing)); cancelling
completes such a held-back unpairing.

### Carrying out a deletion

A worker looks every minute for deletions whose request the anchor confirmed at least 7 days ago; that alone makes one
due (`users.delete_due_at` is display only; while the anchor is lost nothing is deleted). For each, in one transaction
with the account row locked: the anchor marks the deletion as being carried out; the phones' grants (held-back ones
included, through the same unpairing completion every reset path uses) and the API credentials' write grants are
withdrawn from their files outside Postgres; on an instance with Sign in with Apple, the kept refresh token is revoked
at Apple before the transaction opens, never while the account row is locked, and only while the deletion is still due,
checked right before the call; if a cancel lands after the revocation, the owner gets a notice to link Apple again (a
refused revocation does not hold the deletion up: the token stays as a pending revocation, tried again from 5 minutes on
with doubling pauses of at most 12 hours, and forgotten once Apple accepts or after 7 days; a deletion only found
committed later, after a lost reply, gets the same; a key that can no longer sign the client secret counts as a refused
call, and one account failing never holds up another's deletion or retry); and every row of the account goes, in every
table, the account row last. A failed transaction leaves the account and its request in place, with those grants already
gone (rights are only ever taken away first), and the next run tries again; if the owner cancels after such a failure, a
notice tells them to pair their phones again and to make API credentials that write again; a commit whose reply was lost
is finished from the database at the next run. Each deletion logs one line without any identifier. Deleting the owner
account leaves the instance without an owner: it then issues a setup token again (see
[claiming](#claiming-a-new-instance)), and the remaining accounts keep working but cannot invite anyone.

### What the anchor keeps of a deleted account

Only a tombstone: the deletion time, under the key
`SHA-256(canon("VS1","deleted-account",user_id))` (first 16 bytes), so the file no longer lists the account's id, its
manifests, identity key or request times. Whoever holds the id (an older database backup does) is still recognised:
the anchor never vouches for that account's manifest again and takes no new one for it, and every way in refuses the
account: sessions, passkey and Apple sign-in, API credentials and phones. An account put back from a backup therefore
cannot sign in, pair, sync or read. The tombstones live only in the anchor file: if that file is lost or rolled back
(which needs access to the data volume, not just the database), they are gone with it, and the check does not look at
whether the anchor is marked lost. A due deletion is retried every minute; one account that fails is logged by
exception type and does not hold up the others. Tombstones are never removed; they hold no personal data beyond the
time.

### Queue-signing key rotation

Replace the `qsk` line of the key file and restart. Phones accept a new queue-signing
key within one key epoch. Write-queue
items signed with the old key are refused once phones have the new manifest.

### Notices

Key changes, recovery and resets add a notice to the account's feed, `GET /account/notices` (newest first,
100 at most, with the due time of a pending reset, which a page shows as a banner whatever was read).
`POST /account/notices/{id}/read` marks one as read; it needs a passkey sign-in at most 10 minutes old, so an older
session cannot hide notices from the owner. There is no email yet.

## Pages

| Page | Purpose |
| --- | --- |
| `/signin` | Passkey sign-in, account creation and claiming a new server |
| `/` | Overview: security notices and cancelling a pending reset or account deletion |
| `/setup` | Account setup: consent and the setup QR for the app |
| `/consent` | The consent and privacy text, to read again; agreeing to a newer version of it (see [account setup](#account-setup)) |
| `/data` | The account's sample types and, for a chosen type and days, the first 200 samples as a table and an [interactive chart](data-chart.md), read and opened in this browser by the [browser reader](web-reading.md); the server renders only the frame and opens nothing. Without JavaScript nothing is shown |
| `/devices` | Paired phones, unpairing (a passkey sign-in at most 10 minutes old; the phone that holds the keys only after 24 hours, unless it refuses), and deletes over a phone's daily limit |
| `/context` | Location and device events of one day, in the browser's time zone, as a list and the locations on a map, read and opened in this browser by the [browser reader](web-reading.md); the server renders only the frame and sees no position. Background tiles are off unless set (see [context data](context-data.md#the-map)). Without JavaScript nothing is shown |
| `/api-access` | [API credentials](api.md) |
| `/webhooks`, `/webhooks/keys` | [Webhooks](webhooks.md) and the keys that manage them |
| `/security` | Links to the security pages |
| `/security/passkeys` | The account's passkeys |
| `/security/web-readers` | Browsers the phone approved, and stopping them |
| `/security/new-iphone` | Recovering on a new iPhone |
| `/security/freeze` | Freezing the phone keys |
| `/security/context` | Location and device data |
| `/security/history` | Retired history |
| `/security/reset` | Asking for the delayed reset |
| `/security/delete` | Asking for the account's deletion |
| `/sessions` | Live sessions, sign-out and, for the owner, invites |
