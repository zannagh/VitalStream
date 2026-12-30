# Reading in the browser with phone-held keys

Status: the grant format is fixed, and the server (C#) and the TypeScript client read and check it. The server takes
approval requests and grants, lets the owner stop a browser from the web, and serves sealed reads to a browser whose
grant is in force. No account uses a grant yet.

Once the phone holds an account's keys ([phone-keys.md](phone-keys.md)), the server cannot open records for the web pages
any more. Instead a browser makes its own X25519 key, the phone approves it, and the phone wraps the chosen group keys to
it. The server only passes sealed records on, as the API does.

## The flow

1. The browser makes an X25519 key pair of its own, and asks the server for a **request id**. It sends its public key,
   the SHA-256 of a fresh 128-bit secret for the QR, and a second, 256-bit secret its reads will be signed with (below).
2. The page shows a QR with the request id, the account, the browser's public key and the secret, and the key's eight
   words (fingerprint role `browser-reader`).
3. The phone scans it. It takes the public key from the QR, never from the server. It shows the groups (location and routes
   unticked), the expiry (30 days by default, at most 90) and the words, and asks for Face ID. The screen must make it
   unmistakable that the owner is approving **this one browser**, the one whose page shows the same eight words, and
   nothing else: no wording that reads like signing in or approving the account.
4. The phone wraps each chosen group key to the browser key, signs a **grant**, lists it in a change 0 manifest, and sends
   both with the secret as proof.
5. The browser checks the grant against the identity key it pinned, and from then on reads sealed records under its grant.

## The QR

Compact JSON with exactly the fields `v` (1), `type` (`"vs-browser-reader"`), `server` (the https origin the browser is
signed in to), `account`, `request` (lowercase UUIDs), `key` (the browser's X25519 public key, 32 bytes) and `secret`
(16 bytes), the bytes in base64url without padding. The phone refuses a text longer than 1,024 bytes before parsing,
reads the rest strictly, and refuses a QR for another server than the one it is paired with or for another account than
its own, which it takes from its pin, never from the QR. It takes the key from the QR, never
from the server. The key's **eight words** use the fingerprint role `browser-reader`:
`SHA-256(canon("VS1", "fingerprint", "browser-reader", key))`, word `i` from bytes `4i..4i+3` as at pairing. Vector:
`vs1/browser-qr.json` (`test/vectors/tools/browser_qr.py`); the phone reads every entry, and the phone and the server
give the same words.

## On the phone

- **Approval screen.** Its first line says the owner is approving this one browser, the one showing the same eight
  words, to read the ticked groups until the date shown, and that this is not a sign-in and approves nothing else.
  Location and routes start unticked. 30 days unless changed, at most 90. It offers only the groups the newest
  accepted manifest lists.
- **Approving** builds the grant for exactly the QR's key and request and the phone's own account, the chosen groups at
  the epochs the newest manifest lists, and seals each group key to the browser key after checking it belongs to the listed public key
  (`BrowserApproval`). Its manifest entry goes into the next change 0 manifest, sent first; then the grant, the wraps
  and the QR's secret go to `POST /sync/v1/browser-grants`.
- **Web readers** in Settings lists the account's browsers with what to do: reading, ending within a week, ended, or
  stopped from the web (confirm its removal). The section appears only when the server lists readers, which it does
  only for accounts whose phone holds the keys; for every other account it shows nothing.
- An ended reader is approved again from a new browser QR. The phone keeps a signed upload until the grant is accepted,
  the server refuses it with a reason (which the phone shows) or the reader list settles an uncertain reply. A kept
  upload signed before the account was reset and set up again is discarded, and the phone asks for a new code.
- If the app stops after the manifest listed a grant and before the grant went, opening Settings again finishes it:
  after Face ID the same grant is sent, with no second manifest or grant.
- Settings shows the eight words of the account's identity key from the phone's manifest pin (role `phone-ik`), the
  words the recovery kit and the browser show.

### Required before the phone signs any grant

These checks are enforced by `BrowserApprovalGate`, `BrowserApprovalView` and the phone-key approval flow:

1. **The screen names the browser and the request.** Besides the eight words: which browser asked, labelled
   "Browser (as it says)", in the server's fixed words made from the user agent the browser sent (`BrowserNames`:
   "Firefox on macOS", else "Unknown browser"; nothing of the header itself reaches the phone). A browser can claim
   any name, so the screen says the eight words are what counts. Then when the request was made, the server, the
   account, and the end date as a date, not only a number of days; the date shown is the end of the grant the phone
   signs.
2. **The phone fetches the request first.** `GET /sync/v1/browser-grants/requests/{id}` (the phone's device auth; 404
   for an unknown request or an account whose phone does not hold its keys) gives its state, public key, secret hash,
   times and browser. It must still be pending, its public key must be the QR's, and its secret hash the SHA-256 of the
   QR's secret; a request that does not match is refused, with the reason, before anything is shown as approvable.
   Approving checks it once more.
3. **Owner authentication first.** Face ID, Touch ID or the passcode, as for unpairing: nothing is signed, wrapped or
   sent unless it succeeded for this approval, right after the last check and right before signing. A phone without the
   account's keys cannot approve, so no Face ID is asked for nothing.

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
| 5 | `"browser"` | 7 | The kind; a browser reader takes no other. `"credential"` is the phone's re-approval of an API key ([phone-keys.md](phone-keys.md)) |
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
| `POST /account/browser-readers/requests` | Browser, in a session at most 12 hours old | `{publicKey, secretHash, authSecret}` (base64) gives `{requestId, state, expiresAtMs}`. Open 15 minutes, at most 5 waiting per account (429 beyond); 400 for a key of small order or a missing secret |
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

After a lost reply, the phone resends the same upload while its grant is unexpired, even if the request has since been
cleaned up. If the reply does not settle it, the phone checks its reader list for the same grant, groups and expiry, reports
a stopped or missing reader, and keeps the upload pending if the list is unavailable.

**Sweep.** Before taking a grant and before the phone's list, the server removes the readers the newest vouched manifest
no longer lists. A reader the manifest still lists stays, stopped or expired, with its last use, so the phone and the
devices page show it until the phone signs its removal.

**Stopping from the web** carries no proof from the phone, so it only takes rights away: the wraps are deleted, the
server serves nothing for the grant again, and a notice asks the owner to sign its removal on the phone, which sees
`stoppedAt` in its list. Only the signed grant counts for access, never the other columns.

### Signed reads

A session cookie alone must read nothing, not even whether a grant exists. So the browser signs every sealed read:

- At the request it sends a fresh 32-byte `authSecret` once. Both sides derive
  `key = HKDF-SHA256(authSecret, salt = empty, info = canon("VS1", "reader-auth", user_id, request_id), 32)`. The browser
  keeps only this key, as a non-extractable WebCrypto HMAC key in IndexedDB, and forgets the secret. The server keeps it
  sealed under the instance pepper (bound to account and request), never the secret, and never lists it. The phone never
  sees it: the QR's secret is a different one.
- Each read carries `X-VS-Grant` (the grant id), `X-VS-Time` (unix ms) and `X-VS-Auth`, the base64url
  `HMAC-SHA256(key, canon("VS1", "reader-request", method, path_and_query, grant_id, time_ms))`, with the request target
  exactly as sent. The server takes times within two minutes of its clock; outside them it answers 401 with its time in
  `X-VS-Server-Time` and the body, and the browser signs once more with its offset to it. That answer says nothing about
  the grant and does not count against the session's budget. A read can be replayed inside the window, for the same path
  only.
- **Proxies must pass the request target unchanged.** The MAC covers the path and query exactly as the browser sent
  them; a proxy in front of the server that decodes, re-encodes or reorders them makes every read fail with 404.
- **Changing the instance pepper stops every browser reader.** The signing keys are sealed under it; after a rotation
  none opens, and each browser must be approved again on the phone.
- Vector: `vs1/reader-auth.json` (`test/vectors/tools/reader_auth.py`), checked in C# and TypeScript.

### Sealed reads

`/account/sealed/types`, `/sync-status`, `/samples` and `/samples/{uuid}` answer exactly as `/api/v1` does, in the same
shape; the keys are the phone's wraps, with the grant id as `credentialId`. `/account/sealed/grant` gives the signed grant
and the newest manifest, for the browser to check against the identity key it pinned. A sample page must name `fromUs`
and `toUs`, at most 31 days apart (else 400): browser charts stop at 31 days. **The change feed is served only to
a browser whose owner turned its sealed cache on** (else 404, see below): the data page, map and timeline read one day or
one page by range, and charts at most 31 days.

The server checks, in this order: a session (401); fewer than 30 refused checks for that session in the window (429); an
account whose phone holds its keys (404, before anything else is told); a session at most 12 hours old (403); the three
headers (400); a time within two minutes (401 with the server's time, not counted); a MAC under the grant's key (404, as
for an unknown grant); the reader not
stopped from the web, the newest manifest the anchor vouches for listing the grant's id and hash, and the grant verifying
against that manifest's identity key now, so not expired (403); 503 when the anchor does not vouch. Every refusal after the
account check counts against the session's budget. Only the signed grant gives the groups and key epoch. Cursors are bound
to the grant and never open for a credential, or back. Each grant has its own row budget.

The reader list, the stop, and a request's status need the same fresh session as making a request (403 otherwise), so a
stolen stale cookie sees no reader and no request.

**The 12-hour rule is session freshness.** A session's age is the time since its sign-in, which is a passkey today;
should another sign-in method open a session, the same 12 hours apply to it.

### Sealed cache (not offered yet)

**No page offers this, and no browser keeps a copy.** The server side, the rules (`sealedCache.ts`) and their tests exist, but
`reader.ts` connects no store, so a reader whose setting is on works as if it were off. To fix before it is connected:

1. A read that is interrupted drops the range's records but leaves the range marked as held.
2. Two tabs each keep their own state of the cache, and overwrite each other's.
3. A range held is served without asking the server, also after the reader was stopped.

What follows is the design. The owner can let one approved browser keep a sealed copy of what it read, so a later visit loads only what changed. It
is a setting of that browser reader on the server (`browser_grants.cache_on`), off unless turned on, set from the data
page of that browser (`PUT /account/browser-readers/{id}/cache` with `{"on": true|false}`, a sign-in of the last 12
hours as for every reader route, which a live session always is; 404 for a stopped or unknown reader).
`/account/sealed/grant` says whether it is on.

- **Only then the feed.** `/account/sealed/changes` (the API's change feed, same shape and limits) and
  `/account/sealed/changes/start` (a cursor at the account's newest change, so the browser never reads the history
  before it) answer only a reader with the setting on; any other gets 404, as before. The feed gives the reader nothing
  a range read of its groups would not.
- **What is kept.** Sealed records exactly as the server sent them, with the data key each names and the page's group
  wraps, in the reader's IndexedDB database (`cache-records`, `cache-state`, version 2), per account and bound to the
  grant id and key epoch: another grant or a new epoch starts the cache over. No plaintext, no group key. Location and
  device records are never kept, nor their groups' wraps, so the context switch stays in force. Types and times are
  visible to whoever uses the computer's account; the setting's text must say so.
- **What a copied profile can do.** Whatever form the browser's key is kept in, a copy of the whole browser profile
  carries it along. Without the cache such a copy still needs the server, which refuses a stopped reader. With the cache
  on, it can open the cached ranges offline, until this browser reaches the server again, learns that its approval was
  stopped and forgets everything. The setting's text must say this plainly; it is why the cache is off by default.
- **When it is used.** A range is served from the cache only once it was read whole from the server (`rangePages.ts`);
  what the cache held of it before is dropped first, and a read cut short or aborted leaves it not held. Once per page
  the reader applies what changed since its cursor: deletions leave, stored records in ranges held replace their copies.
  A cursor too old (410, after 29 days) starts the cache over; a 404 (the owner turned it off) drops it; any other
  error leaves this page reading from the server. A stored record whose start moved out of every range held leaves the
  cache. Any error of the store itself (a full quota, a failed write) drops the whole cache, and the read goes on from
  the server; once the reader closed (the lock, leaving the page), nothing is written any more.
- **When it goes.** Turning the setting off, forgetting the reader, a refusal marked to forget, an explicit sign-out and
  the account's deletion (both the whole database, see below) delete it. A session that ends by itself leaves it.
- The tests run the rules on an in-memory store only.

**Forgetting the key.** The browser forgets its reader key only on refusals (non-2xx answers) the grant check marks
with `X-VS-Reader: forget` (an account whose phone does not hold the keys, an unknown grant, a wrong MAC, a grant not in
force). A 403 that a read gives for a group the grant does not open leaves the key alone.

**Known limits.** A reset or account deletion removes the readers with the account's rows; a reset that keeps a phone
chain leaves them, like the chain itself, until the recovery path.

- **The Worker has no integrity attribute.** Browsers take none for Worker scripts. The hash in the Worker's file name
  binds its content by convention only, and integrity on a same-origin script never protects against the server itself.
- **Another script can take the policy name.** A same-origin script that runs first can create the `vs-reader` Trusted
  Types policy, so the reader's `createPolicy` throws and it cannot start its Worker. That denies service only, and it
  already needs script execution on the site.

## The reader in the browser

`web/reader` builds two files into `wwwroot/reader`, each named by its content and served as immutable: the module a page
loads (`<ReaderScript />`, with its SHA-384 integrity from `reader-assets.json`) and the Worker it starts. CI checks that
the committed files are exactly what the sources build (`npm run check`). The noble packages are pinned, and the bundle
reuses the TypeScript client's sources.

- **Keys.** WebCrypto makes the X25519 key pair (`extractable: false`) and the HMAC signing key; both are kept as
  `CryptoKey`s in IndexedDB (`vs-reader`), one entry per account id, which cannot be exported from there either, except
  that Safari needs another form for the X25519 key (next point). Two
  accounts signed in one after the other in one browser profile never share a reader. For one account the keys
  are forgotten when the server marks a refusal to forget (above) or on "Forget this browser", which also reports when
  the server did not confirm the stop; for every account on an explicit sign-out or an account deletion (below). A
  browser without X25519 in WebCrypto is refused. `deriveBits` gives the Diffie-Hellman result, and
  the client's HPKE code does the rest.
- **Where a stored X25519 key does not come back (Safari).** WebKit stores an X25519 `CryptoKey` in IndexedDB without an
  error and reads the whole record back as `null`; AES and HMAC keys survive. So before the server is asked for a request,
  the page writes the new key to the store and reads it back, in one transaction that leaves nothing there, and
  checks that it still opens a message (`web/reader/src/keptKey.ts`; no browser is recognised by name). If it does not, the
  page makes another key, extractable only inside the function that wraps it at once with `wrapKey` (PKCS #8, AES-256-GCM)
  under an AES key that cannot be exported, tests that form the same way, and binds it to the account and the request
  once the server has named one (additional data `canon("VS1", "reader-key-wrap", user_id, request_id)`). For that binding
  the page unwraps the key once more in a form that can be exported and wraps it again at once, under a new AES key; only
  the bound form is stored. The Worker unwraps it into a key that cannot be exported. The raw bytes
  never reach this code. In a browser that gives neither form back the page says so, before any request or code. A record an
  earlier version lost this way counts as no reader.
- **When a session ends by itself**, by idling, by its 12 hours or because it was ended from another browser, only opened
  data goes: the page that comes up signed out sends the `vs-lock` broadcast, and open tabs drop their group keys and what
  they show. The reader's key and its identity pin stay, and read nothing without a new sign-in.
- **After every sign-in** the first page sends the same broadcast, told by a cookie set with the session
  (`__Host-vs_signed_in`, cleared at once): another tab may still show the account signed in before. The same account's
  tabs close too and open again on reload.
- **An explicit sign-out** (the form on `/sessions`) ends this browser's reader. The form names the grant this browser
  holds (`js/sealed/sign-out.js` fills it in ahead of time), and the server stops it once the session has ended; a stop that
  fails or takes over 3 seconds is logged and changes nothing about the sign-out, and the reader can still be stopped
  under Web readers. The answer, a redirect, sets the one-time cookie `__Host-vs_reader_forget` (readable by script, Secure,
  SameSite=Strict, 400 days, as the next page may load much later). On that page `lock.js`, which runs before every other
  script, deletes the reader database, has open tabs do the same (`vs-reader-forget` broadcast) and clears the cookie. Opening
  the reader or asking for a new approval finishes a deletion still open first; when that fails, or stays blocked for 5
  seconds, no key is loaded or stored and the cookie stays for the next page. The broadcast carries its time and each reader
  the time its request was made, so a tab that hears it late deletes only what is older than the sign-out, or has no
  usable time, and never a newer reader; only if the database cannot be read does it delete everything. Only that answer, behind the form's antiforgery token, sets
  it: a link, an ended session, ending another session, `POST /auth/logout` or a second tab's sign-in page do not.
- **A deleted account.** The deletion runs days after it was asked for, without a session. A browser that opens a page
  while it is pending gets the account's id in a sealed cookie (`__Host-vs_reader_deletion`, not readable by script);
  its first page after the deletion carries the one-time cookie above, which forgets every account's reader in that
  browser. Cancelling removes it. A browser that was not
  used signed in while the deletion was pending keeps its reader, which opens nothing on the server any more.
- **The Worker** loads the key from IndexedDB itself, checks the grant and the newest manifest (`/account/sealed/grant`)
  against the identity key it pinned at first use, opens each group key the phone wrapped and keeps it only if it
  belongs to the public key the manifest lists for that group and epoch, then opens records. Group keys exist only in
  the Worker, and go on the `vs-lock` broadcast, when the page goes away, on "Forget this browser", and after 15 minutes
  without a read.
  At first use the browser trusts the server-delivered identity key after checking the signed manifest and grant together;
  the owner can compare its words on the phone, but the same server also serves the comparison page.
  A manifest of another identity key later (a new recovery kit, a move to a new phone, or something wrong) opens
  nothing, and the pin is never replaced silently: the page shows the new key's words, to compare with Pinned identity key
  in the iPhone app's Settings, and the way out, which is to sign out, sign in and approve the browser again.
- **What the Worker does not stop.** It keeps opened group keys out of the page's memory. It does not keep a script on
  this origin from using the private key: a `CryptoKey` cannot be exported, but any same-origin script can still ask
  WebCrypto to use it, open wraps with it, or sign reads. **In Safari such a script can also take the private key itself
  away**, as it can unwrap the kept key into one that can be exported. Elsewhere, with that key it could open, on another
  computer and at any time, the group keys wrapped for this one grant, and with them records of the granted groups it gets
  hold of. In any browser it can take those same group keys away by opening the wraps here, so the key adds little. It could
  not fetch anything from the server with the key: reads also need the session and the signing key, which cannot be
  exported in Safari either. Nor could it approve a browser, sign a grant or open anything of a group or a grant other than
  this one. A sign-out or a stop does not take back a key already taken. Trusted Types, the CSP and integrity make such
  a script hard to get in; once one runs, stopping the reader cuts off further reads, and only new group keys from the phone (a new
  recovery kit makes them) put data stored afterwards out of its reach.
- **Pages that show values** clear what they rendered when the data closes (the `vs-lock` broadcast, as the chart does
  today) and on `pageshow` with `persisted`, so a page restored from the back-forward cache shows nothing old.
- **The page** signs every read (`X-VS-Grant`, `X-VS-Time`, `X-VS-Auth`), passes sealed answers to the Worker and gets
  opened records back. It exposes `globalThis.vitalStreamReader` (`start`, `requestApproval`, `checkApproval`); pages
  build their DOM with `textContent` only.
- **CSP.** `worker-src 'self'`, `require-trusted-types-for 'script'` and `trusted-types vs-reader`: the one Trusted Types
  policy turns exactly the Worker's URL into a script URL. `script-src` and `connect-src` stay `'self'`. Integrity on a
  same-origin script does not protect from the server itself; it pins what this server build serves.

**The walk in real browsers.** `npm run test:browsers` in `web/reader` opens the data page in headless Chromium and WebKit
(`playwright-core`, pinned) with the real markup, scripts, bundle, Worker and Content-Security-Policy, a faked server and a
phone's approval, one of them made by the phone's own code (`vs1/browser-approval-roundtrip.json`). It goes from the code
through the approval, a reload, a restarted browser and a lock from another tab to the sign-out. It is not part of CI. A
browser that is not installed is skipped and named; `npx playwright-core install chromium webkit` installs both. WebKit is
the engine of Safari, not Safari itself.

## Pages

For an account whose phone holds the keys (`key_authority = Phone`, which every account has; one rule, `PhoneKeyedAccount`,
read once per request) the server renders frames only.

- **Data.** The server renders a form and an empty table (`SealedData`; its parts are named `sealed-…`, apart from
  the chart's own) with the account id, the reader module (with
  its integrity) and `wwwroot/js/sealed/data.js`. The script opens the reader, lists the types from
  `/account/sealed/types`, and shows one type over 1 to 31 days, the first 200 samples, with `textContent` only. It
  opens on a common type, else the one with the newest sample, on the day its newest sample starts (`latestStartUs`).
  Its clears listen before the reader opens, so a lock while it opens still empties the page. Without a grant, with an
  ended one or after an error it says so and shows nothing. On the lock broadcast and on `pageshow` with `persisted` it
  empties the table and the type list and closes the reader.
- **Charts.** The data page's chart explorer gets its series from `sealedSource`: the browser
  reader reads the type's samples over the range page by page, signed, at most 50,000, and hands each page to its Worker
  as it arrives, under the read's own id; the Worker keeps only each record's time and number and at the end sums them up
  (every number as a point up to 3,000, else at most 600 buckets of minimum, maximum and mean; read
  newest first, ties by uuid, the newest number's unit wins, others are counted). The shared vector
  `test/vectors/series-buckets.json` holds the bucketing, with C# `SeriesBucketing` as the reference. A refusal keeps its
  status: 401 clears the chart, 429 asks to wait a minute. Choosing another type or range aborts the read under way: it
  stops before its next page, and the Worker drops what it had of it, so two reads never mix. Open ranges, and ranges
  longer than 31 days (a year for quantity types, see below), are refused before anything is read; an ended approval
  clears the chart. A browser grant has its own row budget of 60,000 samples a minute, enough for a month of heart rate.
- **Long charts from the phone's hourly summaries (W8).** For a quantity type and a range over 31 days, up to a year,
  the newest 31 days of the range (from a whole hour on) are read as samples, and the time before from the phone's
  hourly summaries of the type's group, 31 days per read (`web/reader/src/summary.ts`). The Worker keeps only the
  charted type's hours, takes each raw sample as an hour of one, and merges them into at most 600 buckets of whole
  hours, the mean weighed by count; the newest raw sample's unit wins, others are counted. The chart says where the
  summaries end and that data reaching the phone after a day was summed up is not in them; zooming in to 31 days or
  less reads the samples again. The data page does not list the summary types.
  - **The records.** One per group and UTC day, of type `VitalStreamSummary<Group>` (activity, body, vitals, sleep,
    nutrition, reproductive: the groups with quantity types), in the group they summarize, so the same grant opens
    them. A record starts at that day's midnight UTC and ends at the next; its payload is
    `{"hourlySummary":{"hours":[[hourStartUs,count,min,max,mean],…],"type":"HKQuantityTypeIdentifier…","unit":"…"},"kind":"hourlySummary"}`,
    one entry per UTC hour in which samples of that type start, in time order; one record per type and day. **A
    sample counts in the hour it starts**, whatever it lasts, as raw samples are charted by their start.
  - **Identity.** The phone makes a record's uuid from the account, the inner type and the day, so a retry, a crash
    or a reinstall can never write a day twice: the server refuses a uuid it holds. The server could guess the inner
    type from the uuid; it already sees every raw sample's type and time, so it learns nothing new. Should two records
    of one type and day still reach a browser, it draws the one with the lowest uuid and counts the other's samples.
  - **Final once written.** The phone writes a day once it is 48 hours old and never again: samples cannot be
    replaced, and deleting to rewrite would spend the daily delete budget. Data that reaches the phone later is in the
    samples, not in the summary. Only quantity types are summed up; categories, workouts and series keep the 31 days.
  - **Writing (W8b).** In a sync step of its own after the writes, and only while history may go out (Wi-Fi or power,
    or the owner's mobile-data setting), the phone writes the due days of each group whose key it holds: from a year back, at most
    14 days per group and sync, each once it ended 48 hours ago (`SyncEngine+Summaries.swift`, `HourlySummaryDays`). It
    reads each quantity type's samples that start in the day from Health (`HealthKitQuantityDays`), in the unit raw
    samples of the type carry; values in another unit than the day's first are left out of that record. A group's next
    day moves on only once its records were acknowledged; Health not answering ends the summaries of that sync. Their
    errors never fail the sync nor hold back what came before: a refused batch (a 4xx) or full storage (413) pauses
    summaries alone for a week, a server asking to wait (429) pauses uploads as after any batch, anything else waits
    for the next sync. A background task
    out of time ends them between types. A type
    the owner allows later gets no summaries for days already written. Only with a summary reader, which the app passes
    for an account whose phone holds its keys; until the move to phone keys exists in the app it passes none, and no
    summary is written.
  - **Reading rules.** A record that does not start at midnight UTC or does not last exactly one day, whose inner type
    is not a quantity type of the record's own group, whose payload is not exactly that shape, or that has an hour off a
    whole hour, outside its day, out of order or twice, a count below 1 or not whole, or numbers that are not finite with
    min ≤ mean ≤ max, is unreadable as a whole and counted so. The phone never writes an inner type outside the
    record's group. One chart reads at most 20,000 summary records (a year of 50 types of a group); past that it asks
    for a shorter range. Summary hours in another unit than the newest samples are counted and said apart: the unit
    changed within the range. The shared fixture `test/vectors/vs1/hourly-summary.json`
    (`test/vectors/tools/hourly_summary.mjs`) holds the exact texts the phone writes and the texts a reader refuses;
    the browser's reader checks both, and the phone's writer (W8b) the written ones.
- **Location (`/context`).** The server renders a day form, a `<template>` of the map's frame (`MapFrame`)
  and an empty timeline (`SealedContext`). `wwwroot/js/sealed/context.page.js` reads one day
  (`context.day.js`): the location and device types the server lists (visits, workout start and end, locations, track
  points, Wi-Fi, charging), page by page, at most 2,000 records of each; opens on the day of the newest position or
  route, else of the newest event; and draws the timeline rows and the map points with the server's texts
  (`context.js`), days and times in the browser's own zone (`zones.js`, from `Intl`; no cookie). For each day it copies
  the map's frame, fills its lists of points and routes and lets the map script draw it. Context data that is off is said
  so (423). Only the newest day asked for is shown: an older read that ends later is dropped, its error too.
- **Workout routes.** When the grant opens the routes group, the page reads the day's routes as the server's
  `DayRouteReader` does (`routes.js`): the route records from a day before the day to its end, ordered newest first and
  then by uuid as the server lists them, the newest 600 kept (the sealed pages come oldest first, so the browser reads
  the listing whole, up to 5,000, and orders it itself), one series
  per start and end that ends in the day or later, at most 8, each read whole when the listing was cut; chunks assembled
  by index, thinned to 12,000 points together, and matched to the workout that overlaps most (workouts group, at most
  1,000) for their labels. Inside a workout's window its route takes precedence: the phone's points there leave the map
  and the timeline, and the timeline gets the workout's start and end rows (`workouts.js`, the port of
  `WorkoutTimelineRows`). Records too large for a page come without ciphertext and count as missing points.
- **What the grant opens.** The reader tells the page the groups of the signed grant as its Worker checked them, not as
  the server says, and the page reads only types of those groups (the server's list says only which exist). Without
  location the page says this browser is not approved for location, and still shows Wi-Fi and charging (device) and
  routes when the grant opens those; with none of them it reads nothing. A clear (the lock broadcast, `pageshow`)
  also drops a read still under way.
- **Same texts and times.** The shared fixture `test/vectors/context-lines.json` (`test/vectors/tools/context_lines.mjs`)
  holds times and day ranges in five zones (an hour that comes twice, a day the clocks skip, a half-hour shift) and
  timelines of made-up records (Wi-Fi names with a lone surrogate, cut at 64 inside a surrogate pair, or holding markup);
  the C# tests check them against `DayZone`, `ContextEventText`, `ContextEventLine` and `ContextTimelineRows`, the JS
  tests against the port, which also gives the titles and texts of `vs1/context-location.json`. Years 1 and 9999 are
  checked in UTC only. `test/vectors/context-routes.json` (`context_routes.mjs`) does the same for routes: listings with
  duplicate, missing and unreadable chunks, workouts of several kinds, back-to-back workouts, a route from the day before,
  thinning and more than eight series; checked against `DayRouteReader`, `WorkoutRoute`, `DayRoutes` and
  `WorkoutTimelineRows`.
- **Home.** The data tile says the data is read in a browser the phone approved; there is no unlock tile and no setup
  prompt.
- **Header.** Every page of such an account says `data-lock="reader"` and has no lock link: there is no passphrase lock,
  and `lock.js` must not take the page for a closed one, or every page would empty the other tabs. Signed-out pages stay
  `closed`.
- **Same columns as the server's pages.** `wwwroot/js/sealed/format.js` and `typeNames.js` port the value column
  (`PayloadSummary`, `SampleValue`, `CorrelationSummary`, `SeriesSummary`), the stored-content column, the times and the
  type names. The shared fixture `test/vectors/value-column.json` (`test/vectors/tools/value_column.mjs`) holds 39
  payloads, edge times and the name of every type the server knows; the C# tests check every entry against the server's
  code, which is the reference, and the JS tests against the port. Like .NET's reader, the port refuses JSON nested more
  than 64 deep, and a summary that meets a string with a lone surrogate gives up (the server's content check no longer
  fails on one). Numbers follow .NET's `0.######` (15 significant
  digits, then six decimals, half away from zero). Whole numbers are told from ones written with a fraction through the
  JSON source text where the browser gives it; a browser without it takes `3.0` as whole, which only changes a count's
  text.

## Test vectors

`vs1/browser-grant.json`: `uv run --no-project --with cryptography python test/vectors/tools/browser_grant.py`. The C#
tests verify, read back and sign each accepted entry; the TypeScript tests verify and read back each one. Every refused
entry fails with its reason in both.
