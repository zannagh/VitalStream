# VitalStream

A self-hostable open-source application that collects Apple HealthKit data and provides it via a secure REST API.

**Status:** early. The web host has its security baseline, health endpoints, passkey sign-in, server-side sessions on a
PostgreSQL database, account setup with the encryption keys, phone pairing and upload of encrypted samples, API
credentials, the web pages for the account, where the owner can read their samples, read endpoints of the REST API, and
and the write queue between API consumers and the phone.

## Layout

| Path | Purpose (mostly still empty) |
| --- | --- |
| `src/VitalStream.Contracts` | Wire types shared with API clients |
| `src/VitalStream.Crypto` | Encryption suite, no I/O |
| `src/VitalStream.Core` | Entities, database access, services |
| `src/VitalStream.Authentication` | Sign-in, sessions and API credentials |
| `src/VitalStream.Web` | Web host |
| `test/` | xunit tests |
| `src/VitalStream.Crypto/TypeGroups/vs1-type-groups.json` | Sample type to key group map, the single source of truth for server and iOS |
| `docs/api.md` | Reading your data: key pair, credential and code to fetch and open records |
| `docs/webhooks.md` | Webhooks: message format, signature check and code to open messages |
| `test/vectors` | Test vectors shared with other implementations: VS1 encodings, data keys, sample payloads, key wraps, key manifests and the RFC 9180 suite vector |

## Build and test

You need a .NET `10.0.1xx` SDK (see `global.json`).

```bash
dotnet restore --locked-mode
dotnet build -c Release
dotnet test -c Release --no-build
```

### Postgres tests

Tests that need a database are skipped, with the reason, unless `VITALSTREAM_TEST_PG` holds the connection string of a
PostgreSQL 17 server whose user may create databases and roles (a superuser, as in the container below). They only create
and drop databases and roles named `vitalstream_test_*`.
A throwaway server that accepts local connections without a password:

```bash
docker run -d --rm --name vitalstream-testpg -e POSTGRES_HOST_AUTH_METHOD=trust -p 127.0.0.1:55432:5432 postgres:17
VITALSTREAM_TEST_PG="Host=127.0.0.1;Port=55432;Username=postgres" dotnet test -c Release
docker stop vitalstream-testpg
```

## Database

`VitalStream.Core` uses an external PostgreSQL server. `AddVitalStreamData` reads the connection string from
`ConnectionStrings:VitalStream` (environment variable `ConnectionStrings__VitalStream`, for example from an existing
Kubernetes secret). There is no default; the web host does not start without it. The host switches GSS/Kerberos
encryption off (`GSS Encryption Mode=Disable`), so Npgsql does not try to load `libgssapi_krb5`, which the image does not
carry; set `GSS Encryption Mode` in the connection string to choose otherwise.

Migrations are not applied at startup, so that the app can run with a database role that cannot change the schema. Apply
them with the image's `migrate` command (`docker run … <image> migrate`, or `dotnet VitalStream.Web.dll migrate`): it
needs only `ConnectionStrings__VitalStream`, of a role that may change the schema, and exits with a non-zero code when it
fails. The [Helm chart](deploy/chart/README.md) runs it before every sync; [restoring](docs/restore.md) has its own
runbook. To add a migration after changing the model, with the `dotnet-ef` tool:

```bash
dotnet ef migrations add <Name> --project src/VitalStream.Core --output-dir Migrations
```

The migrations create the `btree_gist` extension (shipped with PostgreSQL, and trusted, so the role that applies
migrations needs `CREATE` on the database, not superuser). Managed hosts may allow only listed extensions: on Azure
Database for PostgreSQL add `btree_gist` to the server parameter `azure.extensions` first; check your provider's list
otherwise.

The `ApiReadIndexes` migration builds two indexes on `samples` with a plain `CREATE INDEX`, and `ContextTombstoneIndex`
one more (the deleted rows by user, group and change, for feeds without stored context rows); that blocks writes to the
table until it is done: uploads and deletes wait for it (or time out), reads go on. The time grows with the number
of samples, so on a large database apply it at a quiet time.

A later migration that adds an index to `samples` should build it with `CREATE INDEX CONCURRENTLY`, so that uploads go
on meanwhile. PostgreSQL does not allow that inside a transaction: run it with
`migrationBuilder.Sql(…, suppressTransaction: true)` in a migration that holds nothing else. A build that fails or is
interrupted leaves an invalid index of that name behind, so run `DROP INDEX CONCURRENTLY IF EXISTS` first, the same way.
Migrations that have shipped stay as they are.

Every row belongs to one user. A database context is bound to the signed-in user (`ICurrentUser`): queries only return
that user's rows, saves can only change them, and with nobody signed in nothing is visible. Code that has to look across
users, such as finding a credential by its hash, must say so with `IgnoreQueryFilters()`. Purge jobs use bulk
`ExecuteDelete` or `ExecuteUpdate` (or an explicit system context, if one is added), not `SaveChanges`. They handle one
user per transaction, filtering each bulk statement to one user: the change feed locks per user until commit, so a
transaction spanning several users can deadlock.

Transient errors, deadlocks among them, are retried. A transaction you open yourself has to run inside
`Database.CreateExecutionStrategy().ExecuteAsync`, which repeats the whole block. Make the block safe to repeat, also after
a commit whose reply was lost, and create a new context for each attempt.

The save guard only covers `SaveChanges`. `ExecuteUpdate`, `ExecuteDelete` and `ExecuteSql` bypass it, and query filters
do not apply to `ExecuteSql`. A database trigger on every user-owned table rejects changing a row's owner. It does not
stop bulk or raw SQL from reading, changing or deleting another user's rows.

A new entity needs an `OwnedBy` line in `VitalStreamDbContext.Ownership.cs` and, in a migration, an owner trigger; the
tests fail without either. `samples.change_seq`, the change feed position, is assigned by a trigger. Writers of one user's
samples wait for each other until commit, so that a reader never sees a number appear below one it has already seen. A
database role for the app needs `SELECT`, `INSERT`, `UPDATE` and `DELETE` on the tables and only `USAGE` on the
`samples_change_seq` sequence. It must not own them or be a superuser: it then cannot disable the triggers or reset the
sequence.

Type group names are stored exactly as the crypto suite's `vs1-type-groups.json` spells them. Use `TypeGroupNames` to
convert between a name and the `TypeGroup` enum.

Payloads and key material are stored as opaque bytes. Types, times and counts are stored in plaintext.

## Run

Run the host locally (macOS uses port 5000 for AirPlay, so pick another one). Without
`ASPNETCORE_ENVIRONMENT=Development` it insists on the production settings below.

```bash
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/VitalStream.Web --urls http://localhost:5080
curl http://localhost:5080/alive
```

## Configuration

Set these as environment variables, with `__` in place of `:` (`VitalStream__Hosting__PublicOrigin`).

| Setting | Default | Meaning |
| --- | --- | --- |
| `VitalStream:Hosting:PublicOrigin` | none, required | The URL users open, such as `https://health.example.org`. Must be https and have no path. Requests for any other host name are refused. In Development it is optional and must be http; without it, state-changing requests are refused |
| `VitalStream:Hosting:TrustedProxies:0`, `:1`, … | none | The IP addresses of the reverse proxies that terminate TLS. Their `X-Forwarded-Proto` and `X-Forwarded-For` are believed, nobody else's. If an address is not stable, a private CIDR range of at most /16 (IPv4) or /48 (IPv6) is accepted |
| `VitalStream:Hosting:HealthPort` | `8081` | The only port on which `/health` exists. The host must also listen on it. Never publish it |
| `VitalStream:Hosting:MaxConcurrentConnections` | `256` | Open connections on each public listener, WebSockets included. The health port has no limit |
| `VitalStream:Hosting:MaxConcurrentUpgradedConnections` | `64` | Open WebSocket connections |
| `VitalStream:Hosting:Replicas` | `1` | How many copies of the host run. Only 1 is supported, because rate limits and sign-in state live in the process; any other value stops the start. A deployment should pass its replica count here |
| `ConnectionStrings:VitalStream` | none, required | The PostgreSQL database (see Database) |
| `VitalStream:Setup:TokenFile` | `/var/lib/vitalstream/setup-token` | Where an unclaimed instance writes its setup token (see Sign-in). Put it on a volume only the operator can read |
| `VitalStream:Keys:File` | `/run/secrets/vitalstream-keys` | The instance key file (see Instance keys). Without it the host does not start |
| `VitalStream:Keys:AnchorFile` | `/var/lib/vitalstream/manifest-anchors.json` | Where each account's newest signed manifest is anchored (see Devices). Writable, outside the database and its backups |
| `VitalStream:Keys:DeviceGrantFile` | `/var/lib/vitalstream/device-grants.json` | Which phones, with which key, the server may seal to (see Devices). Writable, outside the database and its backups |
| `VitalStream:Keys:WriteGrantFile` | `/var/lib/vitalstream/write-grants.json` | Which API credentials may queue writes (see Write queue). Writable, outside the database and its backups |
| `VitalStream:Keys:DataProtectionDirectory` | `/var/lib/vitalstream/data-protection` | The host's data protection key ring (antiforgery tokens), so a restart does not invalidate open forms. Writable, persistent, outside the database and its backups; each key is encrypted with a key derived from the instance pepper. The host does not start if it cannot create and write to it |
| `VitalStream:Keys:RefuseStartWithoutAnchorFile` | `true` | Stop when the anchor file is missing although accounts have manifests (checked in the background at start). Set to `false` only to start anyway after checking (see Devices, manifest anchor): resets, recoveries and pairing then stay refused |
| `VitalStream:Keys:RetagSignInRows` | `false` | Allow tagging existing passkeys and Apple links on an instance with accounts whose anchor file was missing at start or is marked lost (see Passkeys). Set only after checking those rows |
| `VitalStream:Keys:AllowUnlockedMemory` | `false` | Start even though memory cannot be locked, so key material could be swapped out |
| `VitalStream:Apple:Enabled` | `false` | Offer Sign in with Apple (see Sign in with Apple). Off, its endpoints do not exist and its secrets are not needed |
| `VitalStream:Apple:AppBundleId` | `me.zannagh.vitalstream` | The iOS app's bundle id: the audience of identity tokens the app sends |
| `VitalStream:Apple:KeyRingDirectory` | `/var/lib/vitalstream/apple-keyring` | The key ring that seals Apple sign-in state. Writable, persistent, outside the database and its backups |
| `APPLE_SIGNIN_PRIVATE_KEY`, `APPLE_SIGNIN_KEY_ID`, `APPLE_SIGNIN_TEAM_ID`, `APPLE_SIGNIN_SERVICES_ID` | none | The Sign in with Apple key (PEM of the .p8), its key id, the team id and the Services ID, as environment variables. Required when Apple is enabled |
| `VitalStream:Apns:Enabled` | `false` | Send phones a silent hint when a write is queued for them (see Write queue). Off, phones poll and the push-token paths do not exist |
| `VitalStream:Apns:UseSandbox` | `false` | Send hints through Apple's development gateway |
| `APNS_PRIVATE_KEY`, `APNS_KEY_ID`, `APNS_TEAM_ID`, `APNS_TOPIC` | none | The APNs token key (PEM of the .p8), its key id, the team id and the app's bundle id. Read from the process environment only, never from configuration files or other providers. Required when APNs is enabled |
| `VitalStream:Map:TileUrl` | none (off) | Background tiles of the location map, loaded by the viewer's browser; that host learns which areas are viewed. `https://tile.openstreetmap.org/{z}/{x}/{y}.png` turns on OpenStreetMap's. See [context data](docs/context-data.md#the-map) |
| `VitalStream:Map:Attribution` | none | The map's credit; required for a tile host other than OpenStreetMap's |
| `VitalStream:SignUp:PublicEnabled` | `false` | Open sign-up for people the owner did not invite (see Sign-in) |
| `VitalStream:PhoneSetup:Enabled` | `false` | New accounts get their keys from the phone, with no passphrase (see [phone keys](docs/phone-keys.md#setup-a-new-account-gets-phone-keys-from-the-start)). Off, new accounts are made with a passphrase as before |
| `VitalStream:PhoneSetup:AppLink` | none | Where the setup page sends the owner to get the app (https only) |
| `VitalStream:Telemetry:OtlpEndpoint` | none (no export) | OTLP/gRPC collector for traces and metrics. Use only one you run yourself |
| `VitalStream:Telemetry:OtlpEndpointIsInCluster` | `false` | The collector address must be https unless this says it is reached inside the cluster or on the same host |
| `VitalStream:Telemetry:TraceSampleRatio` | `1` | Share of requests that are traced, from 0 to 1 |

Outside Development the host does not start without a public origin, or when it listens on plain HTTP and no trusted
proxy is set. It answers plain HTTP requests with 403, and requests whose `Host` is not that of the public origin with
400, except for the health endpoints. Your proxy must therefore pass the original `Host` on. List your proxy's own IP
addresses: anything a trusted entry covers can claim that a request arrived over TLS. `TRACE` gets 405. Incoming
trace and baggage headers are ignored. HTTPS responses carry HSTS with `includeSubDomains`, so every host below the
public host name must serve HTTPS too.

| Endpoint | Meaning |
| --- | --- |
| `/alive` | The process answers. Public. Use it for outside uptime monitoring, and on the health port for liveness probes |
| `/health` | All health checks pass. Health port only. Use it for readiness probes |
| `/healthz` | Same as `/health` |

For example, listen on both ports with `ASPNETCORE_HTTP_PORTS="8080;8081"` and publish only 8080. Point every probe at
the health port: when the public port is full, a probe sent there fails and a healthy container gets restarted.

## Web pages

The browser UI is Blazor with static server rendering only: each page is plain HTML and each action a form post with an
antiforgery token. There is no interactive render mode, so no circuit, WebSocket or framework script, and no account
data is held between requests. The scripts are small files of the instance's own: passkeys on the sign-in page, a copy
button for new credentials, and the interactive chart on the data page (`wwwroot/js/chart`). Every page needs a
session unless it is marked `[PublicPage]` (only `/signin` is); without one the request is redirected before anything
of the page runs. A form calls the same handler as the matching JSON route, behind the same per-client limit, so the
answers and limits below apply to the pages too. The keys for antiforgery tokens live in memory, so a form left open
across a restart has to be loaded again. A token belongs to the session it was served to. That in-memory key ring
replaces data protection for the whole host: anything added later that must read protected data after a restart needs
persisted keys of its own. Pages have no `<base>` element (the policy forbids it), so every link, form target and
redirect starts at the root.

| Page | Purpose |
| --- | --- |
| `/signin` | Passkey sign-in, account creation and claiming a new server |
| `/` | Overview: security notices and cancelling a pending reset or account deletion |
| `/setup`, `/setup/confirm` | Account setup: consent, passphrase, recovery code |
| `/unlock` | Unlocking and locking the session's keys. Every page's header shows the state, and a banner a pending reset |
| `/data` | The account's sample types and, for a chosen type and days, the newest 200 samples as a table and a chart drawn on the server. Needs an unlocked session. The choice is sent as a form, so it never appears in an address. The type picker shows the unit each type's newest sample is stored in, when it carries a number with one: the phone's upload unit, which is not always the [write catalogue's](test/vectors/upload-units.json). The type list shows each type's count, first and last sample start, and when its newest sample was uploaded, so a type whose uploads stalled stands out; building it may take 5 seconds at most (a message replaces it after that). Listing the types counts against the per-client limit; a sample whose ciphertext is over 8 KiB is not loaded and is shown as too large. With JavaScript the chart is [interactive](docs/data-chart.md): drag to select a range or to scale an axis, covering every sample of the range |
| `/devices` | Paired phones, unpairing, and the pairing QR code, drawn on the server as SVG, with the identity key's fingerprint words to compare with the phone's |
| `/context` | Location and device events of one day (in the browser's time zone, which a script names in the cookie `__Host-vs_zone`, over plain HTTP `vs_zone`; else UTC) as a list and, with JavaScript, the locations on a map. Background tiles are off unless set (see [context data](docs/context-data.md#the-map)). Needs an unlocked session; the day is sent as a form |
| `/security` | Passphrase change |
| `/security/keys`, `/security/keys/confirm` | A new key for one data group, or all keys with a new recovery code |
| `/security/recover` | Recovery with the recovery code |
| `/security/reset` | Asking for the delayed reset |
| `/security/delete` | Asking for the account's deletion |
| `/security/export` | Downloading the account's data, as stored (encrypted) |
| `/sessions` | Live sessions, sign-out and, for the owner, invites |

In Development, which serves plain HTTP, the antiforgery cookie has no `__Host-` prefix and is not marked Secure. To
sign in there, set `VitalStream__Hosting__PublicOrigin` to the address you open, such as `http://localhost:5080`.

## Sign-in

**Claiming a new instance.** While no owner account exists, the host writes a single-use setup token (256 bits, valid
for 24 hours) to `VitalStream:Setup:TokenFile`, readable by the service user only, and logs only the file's path. Each
start replaces it, an expired one is replaced within 5 minutes, one whose file could not be written within 30 seconds, until the instance is claimed; then the file is
deleted. Whoever presents it creates the owner account, so keep
the file private and claim the instance soon after the first start. Open the public origin in a browser, enter the
token and a name, and create a passkey: that passkey is how the owner signs in from then on.

**Passkeys.** Sign-in uses WebAuthn passkeys only (no passwords). Every passkey row carries an integrity tag,
`HMAC(pepper-derived key, canon("VS1","passkey-row",id,user_id,credential_id,public_key,created_at))`, checked before a
sign-in, so a passkey row someone added or changed in the database signs nobody in. The sign count is outside the tag (it changes with every
sign-in), so someone who can write the database can blind the check that spots a cloned authenticator; a clone still
needs the authenticator's private key. Apple links carry the same kind
of tag over id, user, subject and link time (see Sign in with Apple). **Upgrading:** the first start of this version
tags every existing passkey and Apple link once, writes `row-tags-v1.done` next to the manifest anchor file, and leaves
each affected account a notice; after that, an untagged row is never tagged and stays refused. On an instance with
accounts whose anchor file was missing at start or is marked lost (a replaced data volume, where the marker may be gone
rather than never written), it tags nothing unless `VitalStream:Keys:RetagSignInRows` is set. Until that first
tagging has finished (it runs in the background), existing passkeys and Apple links cannot sign in. **The upgrade
cannot tell a genuine row from one added to the database before that first start, so after upgrading, check every
account's passkeys and Apple link** and remove any you do not recognise. The notice asks the owner to, but someone who
can write the database can delete notices: the operator's review of the passkey and Apple link lists is the real
control. The relying party id is the host name of the public
origin, and only that exact origin is accepted, so a passkey made for one host name does not work on another: choose the
host name before claiming. Passkeys must be discoverable and verify the user (biometrics or device PIN). Challenges are
issued by the server and nothing is kept for a ceremony in progress: its state is sealed with a key that lives only in
the process, into a handle the page holds, and bound to a random value in the cookie `__Host-vs_ceremony` (HttpOnly,
Secure, SameSite=Strict, 2 minutes). A ceremony is accepted once, within 2 minutes, from the browser that started it; a
restart only drops ceremonies in progress.

**Instance info.** `GET /auth/instance` needs no sign-in and may be cached for 5 minutes. It answers
`{"v":1,"signUp":"invite","claimable":false,"source":"https://github.com/zannagh/VitalStream","minApp":"0.1.0"}`:
`signUp` is `open` or `invite`, `claimable` is true while nobody owns the instance (claiming still takes the setup token),
and `minApp` is the oldest app version that works with this server.

**New accounts.** With `VitalStream:SignUp:PublicEnabled` off (the default), an account needs an invite code from the
owner: 128 random bits, valid for 7 days, usable once, stored only as a hash and shown to the owner once. With it on,
anyone can create an account without a code: at most 10 uninvited sign-up starts per client and hour, and 50 finished
uninvited sign-ups per hour for the whole instance. Invited sign-ups never count against either. Only the owner (the account that claimed the instance) can create invites.

**Token hashes.** Session ids, pairing codes, invite codes and the setup token are stored as
`HMAC-SHA256(HKDF(pepper, info = canon("VS1","token-hash")), canon(purpose, token))`, purpose `session` or `code`,, never as a plain hash, so someone who can write
the database but not read the key file cannot store a row for a token they chose (a session, or a pairing code that
would enroll their own phone). Each row also carries an integrity tag under a pepper-derived key over every column the
lookup trusts: a session over its id, account, id hash, creation and expiry; a code over its hash, purpose, account and
expiry. A valid session or code of one's own moved to another account, turned into another purpose (an invite into a
setup token) or made younger fails it, and every lookup and redemption checks it. Whether a code was used is not
covered: a used row put back with its earlier tag would pass anyway, and reusing a code needs its secret, which only its
issuer has. **Upgrading to this version ends every session and voids every unused invite and
pairing code** (sign in again and ask for new codes); the setup token of an unclaimed instance is issued anew at every
start anyway. Replacing the pepper has the same effect.

**Sessions.** A signed-in browser holds the cookie `__Host-vs_session` (HttpOnly, Secure, SameSite=Lax, path `/`, no
domain), a random 256-bit value. The server stores only its keyed hash (see Token hashes). A session ends after 12 hours, or after 60
minutes without a request, or when it is ended at `POST /auth/logout` or `DELETE /auth/sessions/{id}`. Sign-in always
issues a new session and ends the one the browser came with. An account keeps at most 20 sessions; a new sign-in beyond
that ends the oldest.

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

**Limits.** A client is an IPv4 address, or an IPv6 /64. Each may send 30 requests per minute to `/auth`, not counting
reads with a valid session, and 300 session cookies per minute that name no live session; that limit is checked before a
cookie is looked up, and valid sessions are never charged. Each limit tracks at most 50,000 clients. As that table
fills, new IPv6 clients are counted by their /48 and then their /32; once it is full, the oldest tracked client is
forgotten to make room, and the new one is counted by its coarsest key. Like every state change, the
`/auth` endpoints need the public origin in `Origin`.

## Sign in with Apple

Off unless `VitalStream:Apple:Enabled` is set. Only an account that already exists can use it: the owner links an
Apple account to their account first, and from then on can sign in with Apple. An Apple account that is not linked
signs in nowhere, and nothing is created for it. Each link carries an integrity tag,
`HMAC(pepper-derived key, canon("VS1","apple-row",id,user_id,subject,linked_at))`, checked at every Apple sign-in: a
link someone added to the database, or moved to another account there, signs nobody in (see Passkeys for the
upgrade).

**Apple setup.** Team `TEAMID` (your Apple Developer team id). The web uses the Services ID
`me.zannagh.vitalstream.web`, grouped under the App ID `me.zannagh.vitalstream`, with the return URL
`https://health.example.org/auth/apple/callback` (your server's public origin and `/auth/apple/callback`) and the
server-to-server notification URL `https://health.example.org/auth/apple/notifications`. `TEAMID` and
`health.example.org` are placeholders: put in your own team id and host in the Apple Developer portal; the server
itself reads the team id from `APPLE_SIGNIN_TEAM_ID` and its origin from its own configuration.
In Kubernetes the four secrets come from the Secret `vitalstream-apple-signin` through `envFrom`; the host reads exactly
`APPLE_SIGNIN_PRIVATE_KEY`, `APPLE_SIGNIN_KEY_ID`, `APPLE_SIGNIN_TEAM_ID` and `APPLE_SIGNIN_SERVICES_ID`, checks them
at start (the key must be a P-256 key, the ids ten letters or digits) and names a bad one without its value.

**Which user is which.** An Apple user is identified by the `sub` of its identity token only. Apple documents `sub` as
a "unique, stable string" that "uses the same identifier across all of the apps in the development team", and says
that apps in an app group share the primary app's credentials; so the app and the web should see the same `sub`. If
they did not, nothing bad happens: the app path looks the `sub` up and refuses an unknown one. The email address
(often a private relay address, marked as such) is stored for the owner to see and never used to find or match an
account.

**Web flow.** `POST /auth/apple/start` (sign-in) or `POST /auth/apple/link/start` (link) returns Apple's
authorization URL: the code flow with `response_mode=form_post`, the email scope, a random `state` and the SHA-256 of a
random nonce. The state, the raw nonce, the purpose, and for a link the account and the hash of the session that
started it, are sealed into the cookie `__Host-vs_apple` (HttpOnly, Secure, SameSite=None, 10 minutes). Apple posts
the result to `/auth/apple/callback`: the callback clears the cookie, opens the sealed state only with the posted
`state`, refuses it if expired or used before, exchanges the code at Apple's token endpoint (client secret: an ES256
JWT signed with the key, 15 minutes, cached), and checks the identity token (below) against the Services ID and the
nonce. It answers with a redirect to `/?apple=signedin`, `linked`, `notlinked`, `linkrefused`, `cancelled` or `refused`.

| Endpoint | Meaning |
| --- | --- |
| `POST /auth/apple/start` | Starts a sign-in with Apple; returns the URL to send the browser to |
| `GET /auth/antiforgery` | An antiforgery token, for the header it names (`X-CSRF-TOKEN`) |
| `POST /auth/apple/link/start` | Starts linking Apple to the signed-in account; needs the antiforgery header and a passphrase typed within 10 minutes |
| `POST /auth/apple/callback` | Where Apple posts the authorization (not for pages) |
| `GET /auth/apple` | Whether the account has an Apple account linked, and its address |
| `POST /auth/apple/app/nonce`, `POST /auth/apple/app` | The iOS app's sign-in: a nonce to set on its Apple request, then the identity token with the nonce's handle |
| `POST /auth/apple/notifications` | Apple's server-to-server notifications (see Notifications below); only the event type is logged |

**Identity tokens.** RS256 only, with a key from Apple's JWKS (cached; an unknown key id fetches again, at most every
30 seconds; refreshed after 24 hours; RSA keys of at least 2048 bits). `iss` must be `https://appleid.apple.com`, `aud`
exactly the Services ID (web) or the bundle id (app), `exp` in the future, `iat` at most 5 minutes ahead, and the nonce
equal to the one sent. Apple documents no PKCE; the nonce and the cookie-bound state cover what it would.

**Key ring.** The sealed state uses a data protection key ring of its own in `VitalStream:Apple:KeyRingDirectory`,
persistent so a restart does not break a sign-in in progress, and encrypted at rest (AES-256-GCM) under a key derived
from the instance pepper, so a copied volume alone does not open it. A key file that is not encrypted that way (a
planted plaintext key, say) is ignored, and a warning names only its key id. It has its own application name; the
host's default data protection (which antiforgery uses) is unchanged. Changing the pepper voids the key ring, which
only drops sign-ins in progress. The app path's nonces use a key held in the process and live 2 minutes.

**Security notes.**

* Login CSRF: a callback opens only the state sealed in the same browser's cookie, so an attacker's authorization
  posted into a victim's browser is refused. `__Host-` stops sibling subdomains from planting the cookie.
* SameSite: Apple's callback is a cross-site form post, so the correlation cookie must be SameSite=None. It carries no
  authority. The session cookie stays Lax and is not sent to the callback; the sign-in ends the session the browser
  started with through the hash in the sealed state, and a link checks that the starting session is still live.
* Linking needs a POST with an antiforgery token (cookie `__Host-vs_antiforgery`, Strict, and header), the instance's
  `Origin`, and step-up; the link intent is sealed with the state and the provider, so a sign-in callback cannot link.
* Single use: states and app nonces are spent in memory, in a list of Apple's own (20,000 entries) apart from the
  passkey one, so filling it cannot block passkey sign-in. An app nonce is spent only after the identity token has
  verified (signature, audience, nonce and the other checks above). After a restart, a state could be presented again
  within its 10 minutes, but only with the same browser's cookie and an unused code, which Apple accepts once.
* The callback and the notification URL are exempt from the origin check: the callback accepts Origin
  `https://appleid.apple.com`, `null` or none, and the notification URL any; both take no cookie authority.
* No access token from Apple is kept. The refresh token of a web link or web sign-in is kept for one purpose,
  revoking the grant at Apple when the account is deleted: one per account, in `apple-refresh-tokens.json` next to the
  manifest anchor file (outside Postgres and its backups), sealed with AES-256-GCM under a key derived from the
  instance pepper and bound to the link (`canon("VS1","apple-refresh-token",link_id,user_id,subject)`), so an entry
  copied to another account does not open. The app's sign-in yields none; an account linked only from the app has no
  grant the server could revoke (remove it under the Apple ID's settings).

**Notifications.** Apple posts events to `/auth/apple/notifications` as a signed JWT. Each is verified like an
identity token (signature, issuer, audience the bundle id or the Services ID) and refused if its `iat` is more than 10
minutes old. One already acted on, by the SHA-256 of its payload or, when it carries an event time, of its event (type,
user, event time, so the same event signed again counts too), does nothing again; an event without an event time is
deduped on its payload alone; those hashes are kept for an hour in `apple-notifications.json`
next to the manifest anchor file, so a restart does not forget them. Events about an Apple user with a verified link
(a planted, untagged link is ignored):

* `consent-revoked`: the link is removed (Apple signs nobody in until the owner links again, which is the new
  consent), the refresh token is forgotten, and the account is signed out everywhere (sessions end, keys are dropped),
  with a notice. Nothing is deleted; the account's data, phones and API credentials stay.
* `account-delete` (and `account-deleted`): the account's deletion is requested exactly as if the owner had asked
  (see Account deletion), with its 7-day grace, a notice naming Apple, and cancelling by an unlocked session or a
  phone. Never at once.
* Anything else is only logged by type.

## Instance keys

Every instance has a **pepper** (256 bits, mixed into every passphrase's key derivation) and a **queue-signing key**
(an Ed25519 seed; phones pin its public half). Both live in one file outside the database and its backups, so a stolen
database or backup cannot be used to test passphrases offline. Create it once, before the first start:

```bash
(umask 077; printf 'pepper-id=1\npepper=%s\nqsk=%s\n' "$(head -c 32 /dev/urandom | base64)" "$(head -c 32 /dev/urandom | base64)" > vitalstream-keys)
sudo chown 1654 vitalstream-keys   # the image's user (APP_UID); Kubernetes: defaultMode 0440 and fsGroup 1654
```

Mount it read-only at `VitalStream:Keys:File` (a Kubernetes or Docker secret, or a config volume that is not backed
up), readable by the service user only, and keep an offline copy: without the pepper, passphrases no longer unlock
and every account needs its recovery code. Without the file, or with a malformed one, the host does not start. It
logs a warning when the file can be read by its group or others, or lies on the data volume (the setup token's
directory). The `pepper-id` is stored with each passphrase wrap; it is not secret. In the process, the pepper and the
queue-signing key are held in libsodium memory.

Unlocked keys live in libsodium memory, which is locked against swapping. The host checks at start that it may lock
memory (4 MiB) and refuses to start otherwise (raise the container's memlock limit, for example `--ulimit memlock=-1`,
or set `VitalStream:Keys:AllowUnlockedMemory`). Each unlocked session locks about 44 KiB (176 KiB with 16 KiB pages), and
locks beyond the limit fail silently, so prefer an unlimited memlock limit. It also switches core dumps off for itself
and, on Linux, marks itself not dumpable, so other processes of the same user cannot attach to it or read its memory.
Passphrases and request bodies pass through the managed heap, which is not locked; run without swap.

## Account setup

After the first passkey sign-in an account has no keys yet. `GET /account/setup` returns whether setup is needed,
the health-data consent text with its version, and a generated six-word passphrase from the EFF large wordlist
(about 77 bits) with an offer token. `POST /account/setup` takes the name, the consent (`consent: true` and the
version shown), and a passphrase that zxcvbn scores 4, or the offered phrase with its token. The server then makes the
keys: a random root key wrapped under the passphrase (Argon2id, 128 MiB, 3 passes, then HKDF with the pepper) and under
a recovery code (160 bits, no pepper, so it still works after losing the pepper), an identity key and one key pair per
type group sealed under the root key, and answers with the recovery code. It is shown this once. Nothing is saved until
`POST /account/setup/confirm` receives the code's last group, re-typed; then the keys, the consent (version and time)
and the first signed key manifest (its counter is `max(previous + 1, unix milliseconds)`) are saved in one transaction.
Five wrong answers, 15 minutes or a restart drop the setup, which then starts again with a new code.

Setup starts only from a session whose passkey sign-in is at most 10 minutes old (403 otherwise), at most 5 times per
account and 15 minutes (429), and a setup belongs to the session that started it: another session of the same account
can neither replace nor confirm it (409 and 410) until it is done or dropped.

Argon2id runs in a queue: two jobs at once for the whole instance, of which setups of new accounts may take only one,
one job per account (a second one gets 429), first come first served, and at most 10 seconds of waiting (then 503 with
`Retry-After`).

The consent wording is a placeholder until the final text is written.

## Unlock

Reading or changing anything encrypted needs an unlocked session. `POST /account/unlock` with the passphrase opens the
root key, then the identity key and every group key, each checked against the public key stored beside it, and holds
them in this process for that session only: they end after 15 minutes without use, 8 hours after the unlock, on
`POST /account/lock`, on sign-out, and within 30 seconds of the session ending any other way. They are never written
anywhere and a restart drops them. A passphrase wrap made with weaker Argon2id parameters than the current ones is
replaced at unlock. `GET /account/unlock` says whether the session is unlocked and whether its passphrase was typed
within the last 10 minutes, which sensitive actions will require (typing it again is another unlock).

Each client may try 20 unlocks per 15 minutes, and each account may get the passphrase wrong 5 times per 15 minutes;
then unlocking waits for the window to end, even with the right passphrase. Only a passphrase that fails the wrap's
authentication counts as wrong; the client is charged after the account check. Answers: 204 unlocked, 403 wrong
passphrase, 429 limited or the account's previous attempt still running, 503 busy, 409 no usable keys (also a wrap
with KDF parameters out of range, or a lock or sign-out while the unlock ran).

## Key changes

These need an unlocked session whose passphrase was typed within the last 10 minutes (403 otherwise; typing it again
is another unlock). A sign-in alone is not enough.

* **Passphrase change**, `POST /account/passphrase` with the new passphrase (zxcvbn score 4, or the phrase from
  `GET /account/passphrase/offer` with its token): the root key is wrapped again under the new passphrase, and the old
  passphrase wrap is removed in the same transaction. No other key changes and the recovery code stays valid. The
  account's other sessions are locked and must unlock with the new passphrase. **Backups:** a database backup taken
  before the change still holds the old passphrase wrap, and with the pepper the old passphrase still opens that
  backup's keys. If the passphrase may have leaked, rotate all keys instead (see below).
* **Group rotation**, `POST /account/groups/{group}/rotate`: the group gets a new key epoch, and a new key manifest lists
  it. New data is sealed to the new key. Older keys of the group stay, sealed under the root key, so data sealed to them
  stays readable; whoever already holds an old key keeps what it could read, but not what comes later. The account's
  other sessions are locked.

* **Full rotation**, `POST /account/keys/rotate` with a new passphrase, when the passphrase may have leaked: a new root
  key, a new identity key in the next key epoch, signed by the previous one, a new key epoch for every group, every
  existing group key sealed again under the new root key (so older data stays readable), and new passphrase and
  recovery wraps. The new manifest is marked "for cause": phones follow the cross-signature only after their owner
  confirms on the device.

**Recovery.** With a lost passphrase, `POST /account/recover` with the recovery code and a new passphrase, from a session
whose passkey sign-in is at most 10 minutes old. The recovery code opens the root key and the same full rotation follows,
cross-signed by the previous identity key, so phones follow it on their own and the account gets a notice. A wrong code
counts like a wrong passphrase (5 per account and 15 minutes) and leaves a notice. Whoever holds the recovery code and a passkey of the
account can therefore re-key it, with only the notice to show for it. Since a recovery also cancels a pending reset,
such a person can keep cancelling the owner's resets by recovering again, and the owner, without the code, cannot wipe
the account while that passkey exists. There is no remedy in v1: removing someone else's passkey needs the owner to be
able to act on the account, which after their recovery they cannot without the new code. Keep the recovery code as
safe as the passphrase.

Rotation and recovery both answer with a new recovery code, shown once, and change nothing until
`POST /account/keys/confirm` receives its last group (5 tries, 15 minutes, only from the session that started it, which
then holds the new keys; the account's other sessions are locked). The old recovery code stops working.

**Reset.** With both the passphrase and the recovery code lost, the account can be reset. Asking needs **no passphrase**
(that is the point), only a session whose passkey sign-in is at most 10 minutes old and the word typed out:
`POST /account/reset` with `{"confirm":"erase"}` answers 202 with the due time, 72 hours later. Until then any session of
the account that is unlocked (and, with pairing, any enrolled device) can cancel it with `DELETE /account/reset`; a
session that only signed in cannot. A full rotation or recovery also cancels it. `GET /account/reset` and the notice
feed show the due time, and each step leaves a notice. When it is due, one transaction removes the account's samples
(tombstones included), data keys, upload results, queued writes, pending deletes, API credentials, pairing codes, key
wraps, group keys, identity key and manifest, and its sessions are locked. The account, its passkeys, sessions, devices
and notices stay; its devices must be confirmed by their owner before they upload again. Setup then makes new keys in
the next key epoch; **whoever signs in first after the wipe sets it up**, so a passkey held by someone else would let them
claim the empty account (residual: check the notices and your devices during the 72 hours); their manifest carries no cross-signature, so phones
stop and ask their owner before uploading again. Nothing of the old samples or upload results is kept, so a phone may
upload the same sample UUIDs and batch ids again; they are new data.

**Account deletion.** `POST /account/deletion` with `{"confirm":"delete"}` asks for the whole account to be deleted
after **7 days**. It needs the passphrase typed within the last 10 minutes or, for an owner who lost both passphrase
and recovery code, a passkey sign-in at most 10 minutes old (as for a reset), and answers 202 with the due time; asking
again returns the same time. Until then the account works as before, and any unlocked session (`DELETE
/account/deletion`) or enrolled phone (`DELETE /sync/v1/deletion`) can cancel it; a session that only signed in cannot,
so someone holding just a passkey cannot keep the owner's deletion from happening. An account without keys, which
cannot be unlocked, cancels with a passkey sign-in at most 10 minutes old. A key rotation or recovery does not cancel
it. `GET /account/deletion` and the notice feed (`deletionDueAt`, also on the phones' `GET /sync/v1/notices`) show the
due time, every page shows a banner, and each step leaves a notice. As for a reset, the request is recorded in the
manifest anchor as an intent before its transaction commits and confirmed after. **The anchor alone says whether and
when a deletion is due**: pages, the banner, the notice feed, the unpairing hold-back and the worker read it, and
`users.delete_due_at` is written for display only, so clearing or setting that column in the database neither stops,
hastens nor fakes a deletion. Cancelling clears the anchored request first, whatever the database says. A new request
wakes the account's phones with the usual push hint where APNs is on (at most one per phone every 20 minutes), so they
read the notice well within the grace; phones that only poll see it at their next sync. Whether an account without
keys may cancel with a fresh sign-in is also the anchor's call: an account whose anchor holds a manifest has keys,
whatever its row says. Deleting the owner account leaves the server without an owner: it opens its setup again at its
next start, and the delete page says so. While a deletion is pending the last
enrolled phone cannot be unpaired (see Devices); cancelling completes such a held-back unpairing.

**Carrying out a deletion.** A worker looks every minute for deletions whose request the anchor confirmed at least 7
days ago; that alone makes one due (`users.delete_due_at` is display only; while the anchor is lost nothing is
deleted). For each, in one transaction with the account row locked: the anchor marks the
deletion as being carried out; the phones' grants (held-back ones included, through the same unpairing completion every
reset path uses) and the API credentials' write grants are withdrawn from their files outside Postgres; the account's
keys are dropped from this process; on an instance with Sign in with Apple, the kept refresh token is revoked at Apple
before the transaction opens, never while the account row is locked, and only while the deletion is still due, checked
right before the call; if a cancel lands after the revocation, the owner gets a notice to link Apple again (a refused revocation does not hold the deletion
up: the token stays as a pending revocation, tried again from 5 minutes on with doubling pauses of at most 12 hours,
and forgotten once Apple accepts or after 7 days; a deletion only found committed later, after a lost reply, gets the
same; a key that can no longer sign the client secret counts as a refused call, and one account failing never holds up
another's deletion or retry); and every row of the account goes, in every table,
the account row last. A failed
transaction leaves the account and its request in place, with those grants already gone (rights are only ever taken
away first), and the next run tries again; if the owner cancels after such a failure, a notice tells them to pair their
phones again and to make API credentials that write again; a commit whose reply was lost is finished from the database at the next run.
Each deletion logs one line without any identifier. Deleting the owner account leaves the instance without an owner:
it then issues a setup token again (see Sign-in), and the remaining accounts keep working but cannot invite anyone.

**What the anchor keeps of a deleted account.** Only a tombstone: the deletion time, under the key
`SHA-256(canon("VS1","deleted-account",user_id))` (first 16 bytes), so the file no longer lists the account's id, its
manifests, identity key or request times. Whoever holds the id (an older database backup does) is still recognised:
the anchor never vouches for that account's manifest again and takes no new one for it, and every way in refuses the
account: sessions, passkey and Apple sign-in, API credentials and phones. An account put back from a backup therefore
cannot sign in, unlock, pair, sync or read. The tombstones live only in the anchor file: if that file is lost or rolled back
(which needs access to the data volume, not just the database), they are gone with it, and the check does not look at
whether the anchor is marked lost. A due deletion is retried every minute; one account that fails is logged by
exception type and does not hold up the others. Tombstones are never removed; they hold no personal data beyond the
time.

**Export.** `POST /account/export` (passphrase typed within the last 10 minutes; the page is `/security/export`)
streams a ZIP of the account's data as stored. **The server decrypts nothing for it**: every payload, data key, group
key and the identity key are exactly as sealed, and the root key comes only as its recovery wrap, so the recovery code
alone opens everything, offline, without the instance pepper or the server. The passphrase wrap (useless without the
pepper) and everything secret of API credentials are left out. The archive holds `README.txt` (the steps to open it,
with the `VitalStream.Crypto` functions that do each), `account.json` (account, consent, key epoch, identity key,
manifest, recovery wrap, group keys, phones, API credentials by name, scopes and dates), `samples-NNNN.ndjson` (live
samples, 50,000 per file: plaintext columns, data key id, nonce, ciphertext) and `data-keys.ndjson`. Everything is read
in one repeatable-read snapshot; an error ends the download rather than repeating it. One export per account runs at a
time (409 otherwise), an account may start 5 per UTC day (429 beyond, counted in the process), and an export ends after 2
minutes: the snapshot is released and the download is broken off (or answered 503 before its first byte), never left
looking complete (`VitalStream:Export:Deadline`, `VitalStream:Export:DailyExports`). Exporting is allowed during a pending deletion. Keep the file as safe as the recovery code: it
also shows types, times and sources in plaintext, as the database does.

**Queue-signing key rotation.** Replace the `qsk` line of the key file and restart. Each account's key manifest is
signed again with the new key at its next unlock; phones accept a new queue-signing key within one key epoch. Write-queue
items signed with the old key are refused once phones have the new manifest.

**Notices.** Key changes, recovery and resets add a notice to the account's feed, `GET /account/notices` (newest first,
100 at most, with the due time of a pending reset, which a page shows as a banner whatever was read).
`POST /account/notices/{id}/read` marks one as read; it needs an unlocked session, so a session that only signed in
cannot hide notices from the owner. There is no email in v1.

Every key change, and a reset, locks the account's other sessions and refuses unlocks of the account that were still
running when it happened, and the keys a session holds are checked against the account's current key epoch and identity
key before they change anything, so keys read before a change can never be stored or used after it.

## Devices

**Pairing.** A phone enrolls only with a pairing code: 128 random bits, single-use, valid for 10 minutes, stored as a
keyed hash (see Token hashes). `POST /account/devices/pairing` hands one out to a session whose passphrase was typed within the last 10 minutes,
with the server URL and the fingerprints (SHA-256, lowercase hex) of the account's identity key and the instance's
queue-signing key, which the phone pins; the web page shows this JSON as a QR code. A phone without a QR code signs in
with a passkey, unlocks on the same `POST /account/unlock` as the web (same queue, limits and lockout), and asks for a
code with `{"endSession":true}`: the session ends with the answer (the client asks for that; it is a courtesy, not a
control). An account holds at most 5 unused codes and 10
devices. The phone enrolls with `POST /sync/v1/devices` (code, model, OS version, its X25519 key and the SHA-256 of its
first secret); a retry with the same code and secret gets the same device, any other use of a spent code is refused.
Enrollment raises a notice. Device notices show the device's model and enrollment date.

**Device credential.** `vsd_<device id, 32 hex>_<secret, 43 base64url>`, as `Authorization: Bearer`, valid for 30 days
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

**Sync API** (`/sync/v1`, bearer only, paths matched ignoring case). It skips the Origin check and the session
middleware: a cookie sent there is ignored. Its own middleware checks the credential before a body is read, and a body
larger than the endpoint's limit (4 KiB unless stated) gets 413. `GET manifest` returns the signed key manifest with the queue-signing key's statement that it is current
(`Ed25519(qsk, canon("VS1","sync-fresh",user_id,SHA-256(manifest),issued_at_ms))`), so someone who can write the
database but lacks that key cannot serve a phone an old manifest as current; the phone checks it against its pinned
key and its own clock. `POST phone-move/handoff` and `POST phone-move/complete` are the phone's side of the move to phone keys the owner starts
with `POST /account/phone-move`. `GET phone-manifest`, `GET phone-manifest/chain` and `POST phone-manifest` answer only accounts whose phone holds the keys
(none so far; every other account gets 404): the newest phone-signed manifest or a signed "no manifest" statement, the
older ones on the anchored chain, and taking new phone-signed manifests (see docs/phone-keys.md). `GET notices` is the account's notice feed, `DELETE reset` cancels a pending reset, and
`DELETE device` unpairs the device itself. After a reset a device may not upload until `POST device/confirm` records its
owner's confirmation on the phone (accepted once the account has keys again; it raises a notice).

**Manifest anchor.** The server keeps, per account, the counter and hash of the newest manifest it signed, with its key
and group epochs, in `VitalStream:Keys:AnchorFile`, outside Postgres. Each manifest is recorded there before its
transaction commits and marked committed after; each write goes through a flushed temporary file and a rename, and the
directory is flushed too, so it survives a power loss. The freshness statement is signed, and uploads accepted, only while the
database holds the committed manifest or one recorded since; a manifest below that (a database writer putting back an
older one, or a restore of an older database backup) gets 503, and an upload's epochs must also match the anchor. An
account without an entry adopts its current manifest once. If the whole file is missing while accounts already have
manifests (a lost or replaced data volume), the host stops (`VitalStream:Keys:RefuseStartWithoutAnchorFile`, on by
default). An instance counts as fresh only if it has no account row at all and neither the row-tag nor the lost marker
exists next to the anchor file. It finds out without holding up its start: whenever the file is missing at start, resets, recoveries and
pairing are refused until the database has answered; with no manifests there (a fresh instance) that ends, otherwise it
logs an error, writes `<anchor file>.lost` and stops. With the setting `false` it keeps running instead; while the
marker exists, resets are not carried out and recoveries and pairing are refused, since nothing outside the database
says which keys are the accounts' (unlocks still work). Delete the marker only after restoring the file, or after checking
each account's keys, while the host is stopped. **After restoring the database from a backup older than the
anchor file**, the affected accounts stay at 503 until the operator, having checked that the restore was intended,
removes their entries from the file (or the whole file) while the host is stopped; each account then adopts the
restored manifest as on first use. Phones still refuse any manifest older than the one they pinned.

**Identity key anchor.** The anchor also records the identity key of each anchored manifest, so the account's keys are
pinned outside Postgres the way a phone pins them. Keys are opened (unlock, recovery, the end of a rotation) and a
pairing code is handed out, or a phone enrolled, only when the account's stored identity key and key epoch are those of
its stored manifest and the anchor vouches for that manifest. A root key, identity key, group keys or a recovery or
passphrase wrap someone planted in the database therefore unlock nothing, however well they open, and a phone never
pins a planted identity key. A new manifest is anchored only if it follows an anchored one as a phone would accept it:
the same identity key with a higher counter, or a new identity key cross-signed by the anchored one (full rotation,
recovery). The one other way to a new identity key is a reset. Its request is recorded in the anchor as an intent
before its transaction commits and confirmed after; the worker carries a reset out only once a confirmed request is 72
hours old (a due time set in the database alone does nothing), again as an intent before the commit, finished after.
Intents whose commit failed are settled at the next worker run against the database and dropped unless it shows the
step (fail closed). Cancelling, a rotation and a recovery clear the anchored request first, whatever the database says.
A finished reset gives a single allowance, bound to that reset and valid for 14 days, to anchor one new identity key
without a cross-signature; it is used up the moment a manifest with a new identity key becomes the committed one,
whether that happens at the commit or at the next check. Anchor entries written before identity keys were recorded are completed at start (and at the
next sync) from the stored manifest when its hash matches; an entry that cannot be completed refuses key changes until
the operator removes it while the host is stopped, as above, which is also how an operator confirms a key change the
anchor cannot see.

**Upload.** `POST /sync/v1/batches` takes one batch: batch id, content hash, key and group epoch, the data key as the
phone sealed it to the group key, and up to 500 samples (1 MiB of ciphertext) of that one group, each with its plaintext
columns, nonce and ciphertext. The server never opens them. Every sample's type must belong to the batch's group (and
the database ties the group to the data key's); epochs must be the current ones (409: fetch the manifest again). The
content hash is `SHA-256(canon("VS1","batch",batch_id,key_epoch,group,group_epoch,hpke_enc,wrapped_dek,commit_tag))`
followed by `canon(uuid,type,start_us,end_us,source_id,payload_version,nonce,ciphertext)` for each sample in order, and
must match. The same device and batch id with the same hash returns the stored result, also after a commit whose reply
was lost; with another hash it gets 409. Sample UUIDs the account already holds, live or tombstoned, are refused and
listed in the answer; the rest is stored. Uploads of one account run one after another under a lock on its row. The
server keeps a batch's counts for 7 days (for retries), not the list of refused UUIDs: a retry works that out again.

**Upload budgets.** On one UTC day a device may upload 5,000,000 samples or 4 GiB of ciphertext and an account
10,000,000 or 8 GiB; beyond that a batch gets 429 with `Retry-After` until the next UTC midnight. The counts come from
per-device daily rows (`upload_days`) that the database trigger on samples keeps, so no samples are recounted; samples
the account already holds count too (the upload adds them to the same row), since sending them again still costs the
server work, so a phone re-sending its history spends budget but cannot loop for free. An account
stores at most 60,000,000 samples or 48 GiB of payloads (counted by database triggers on every change, so purges free
room); beyond that a batch gets 413 with `Retry-After: 86400`. A refused batch is not recorded, so the phone sends it
again later, the owner gets one unread notice per device, and the log gets a warning naming the budget (event 1 of
`UploadBudget`; no counts, types or identifiers). The numbers fit the first sync of a heavy Apple Watch wearer: 10,000
to 20,000 samples a day, so 20 to 50 million for 6 to 8 years, at about 700 bytes of ciphertext each, arrive within 4
to 10 days and stay below the account's cap. A device may have two uploads or deletes running at a time (429
with `Retry-After: 1` beyond). Each waits at most 5 seconds for the account's lock (503 with `Retry-After: 5` after
that); until the lock is taken the phone's hang-up cancels it, after that it finishes its transaction (the phone sends
the same batch again and gets the stored result) unless the host stops. Any other request a client cancels is logged as a
cancellation (event 4 of `ExceptionBoundaryMiddleware`, status 499) rather than as an error, and the data layer's
errors that only report that cancellation are left out of the log. All six numbers are settings (`VitalStream:Uploads:DeviceDailySamples`, `DeviceDailyBytes`,
`AccountDailySamples`, `AccountDailyBytes`, `AccountMaxSamples`, `AccountMaxBytes`).

**Device deletes.** `POST /sync/v1/deletes` with up to 500 UUIDs tombstones samples the device uploaded itself (others
are ignored), at most 2 % of its uploads a day, but at least 20 and at most 500. Above 50 in a day the owner gets one
notice for that day. The rest wait in `pending_deletes` with a notice, until the owner confirms (`POST /account/devices/{id}/pending-deletes/confirm`, passphrase within 10 minutes)
or drops them (`DELETE …/pending-deletes`, unlocked session). A tombstone reaches the change feed at once and keeps its
ciphertext for 7 days: `POST /account/devices/{id}/restore` with `{"since":…}` (unlocked session) restores what the
device deleted since then. `POST /account/devices/{id}/discard` with `{"since":…}` (passphrase within 10 minutes)
tombstones everything the device uploaded since then. An hourly job drops the ciphertext of tombstones older than 7 days
and the tombstones after 30, one account per transaction.

**Device grants.** The server seals data to a phone (queued writes) or wakes it only if the phone is listed in
`VitalStream:Keys:DeviceGrantFile`, outside Postgres and its backups, with the SHA-256 of the exact key it enrolled with.
A phone is added before its enrollment commits; an unpairing first holds it back and then removes it (also when its row
is missing or already marked unpaired). A phone kept as the last canceller of a pending reset or account deletion stays
held back: no writes, confirming it never lifts that, and it may sign in for nothing but `DELETE /sync/v1/reset` and
`DELETE /sync/v1/deletion`; when the request ends, cancelled, carried out, or (a reset) cleared by a key rotation or
recovery, the unpairing is completed: the phone is marked unpaired
with a notice in the same transaction, and only after that commit is its grant withdrawn, so a failed attempt is simply
repeated. Whatever a path failed to finish, one rule covers it: a held-back grant is valid only while the manifest anchor
shows an open reset or deletion request for the account (the phone is refused otherwise), and the reset worker each tick
and the device grant sweep at start and each hour complete every held-back unpairing whose account has neither in the
anchor. They settle nothing before the start's
anchor file check has asked the database or while the anchor is lost (an empty file then proves no reset ended), and each
completion locks the account row, as a reset request and an unpairing do, and reads the anchor and the grants again under
it. A notice is written only for rows the update actually changed. While a reset is pending, only a phone the grant file names counts as another canceller. A phone signs in at all only while the file names it for its account with
its stored key (suspended or not), so a phone row moved to another account in the database signs in nowhere; a reset suspends the account's phones, and the owner's confirmation on a phone resumes it
only if its stored key still hashes the same. An hourly sweep removes entries whose enrollment never committed, whose phone was
unpaired, or whose credential expired more than a day ago. A device row someone inserted into the database, a key swapped there, or
an unpairing cleared there therefore gets nothing sealed to it. A missing file grants nothing. **Phones paired before
this file existed, or after the data volume was lost, keep syncing but get no writes until they are paired again**
(there is no backfill: the database alone cannot prove which key is genuine).

**Unpairing.** `DELETE /account/devices/{id}` needs the passphrase within 10 minutes; the device's credential stops at
once and a notice is raised. While a reset or account deletion is pending, the last enrolled device cannot be unpaired,
neither from the web nor by itself nor by a replaced secret, so one device that can cancel it remains. A device whose
credential expired does not count.

## API credentials

**Credential.** `vs_<credential id, 32 hex>_<secret, 43 base64url>`, sent as `Authorization: Bearer` to `/api/v1`. The
server makes the 256-bit secret, shows it once and never stores it. It stores the verifier
`HKDF-SHA256(secret, info = canon("VS1","verify",id))`, compared in constant time. **The secret only authenticates; it opens
no data.**

**Keys.** A credential that reads is made with the client's X25519 **public key**. Every epoch of the key of each group it
may read is sealed to that public key (HPKE, `info = canon("VS1","receiver-wrap", user id, wrap id, credential id, key
epoch, group, group epoch)`), and nothing else is. The private key never reaches the server, and the server keeps nothing
that opens these wraps. The public key is covered by the integrity tag, so a database writer cannot swap it. Webhooks and
management keys work the same way.

**Integrity tag.** Every credential row carries an HMAC-SHA256 tag over its id, account, name (shown to the phone as the consumer of its
writes), verifier, scopes, expiry,
revocation and key epoch, under a key derived from the instance pepper (`canon("VS1","credential-row")`), which is not in
the database or its backups. A row someone made, revived, extended or widened in the database fails the tag and is
refused; a leaked revoke of such a row rotates every group. Upgrading to the version that added the name to the tag, and replacing the pepper, both invalidate every credential:
make them again afterwards. Group rotations seal the new key to a credential's public key only if its tag holds, the group is among its tagged scopes,
and the anchor file lists neither it nor the management key behind it as revoked or leaked. A stored wrap proves nothing. While
the anchor is lost, nobody gets a new key. A skipped one is named in a notice, and the rotation goes on. The tag also covers
the creation time, so the length of an expiry cannot be stretched.

**Scopes.** `read:<group>`; `write:<group>` for exactly the group's standard-tier types (refused for a group that has
none, such as reproductive); `write:<type>` for one standard type, or for one restricted type (glucose, blood pressure,
carbohydrates, alcohol, every reproductive and cycle type) only when the request's `consentedRestrictedTypes` names
exactly the restricted types asked for; `writes:read`. Insulin delivery, medication dose events and medication records
cannot be granted, alone or through a group.
What writes do with these scopes is described under Write queue. A credential expires after 90 days unless asked
otherwise, at most after 365.

**Management** (web session only; the API cannot reach it). The web page **API access** (`/api-access`, see [docs/api.md](docs/api.md)) makes, lists, replaces (a new secret and fresh keys for the same groups, taken from the verified row and its key wraps, never its scopes text alone; the old one is revoked right after, as a second call) and revokes read credentials with the same checks as these routes. `GET /account/credentials` lists them without secrets, with
last use and the networks they were used from (IPv4 /24, IPv6 /48, up to 16). `POST /account/credentials` with `name`,
`readGroups`, `writes`, `readsOwnWrites`, `consentedRestrictedTypes`, `expiresInDays` and `publicKey` (needed exactly when it reads) needs the passphrase within 10
minutes, because the server seals the group keys from the unlocked session. `POST /account/credentials/{id}/revoke` with
`reason` `routine` needs only a sign-in, so a credential can be stopped at once; `leaked` needs the passphrase within 10
minutes. Revoking deletes every group wrap, so the private key opens nothing in a later backup either. As `leaked`, every group it could read is rotated: data uploaded afterwards is sealed to keys it never
had, and the remaining credentials of those groups get the new keys. What it could already read stays readable to whoever
holds the private key and an older backup. If a rotation fails, the request gets 409 and asking again rotates again. A group
rotated by hand (`POST /account/groups/{group}/rotate`) also carries the credentials of that group along. Creation,
revocation and the first use from a network (the very first use included) raise a notice naming the credential.

**Revocations are anchored.** Revoking a credential first records its id and expiry in the manifest anchor file
(`RevokedCredentials` of the account's entry, outside Postgres), and only then changes the row; if the file cannot be
written durably the revoke fails and nothing is revoked. A presented credential is refused when the anchor lists it, so
rows of a revoked credential put back from an older backup (with their tag and wraps) authenticate nothing, for reads
as for writes. An entry is dropped by the first anchor write after its credential has expired (an expired credential
authenticates nothing); a webhook, and a row that fails its integrity tag (a database writer may have set its expiry in the past),
is anchored for good. A credential is also refused unless its key epoch
equals the anchored one (the newest committed manifest), so a `users` row put back with an older epoch does not revive
credentials a key change stopped. While the anchor is lost
(`IsLost`: the file was missing with accounts present, until the operator deletes the marker) no credential
authenticates at all, since what the file knew of revocations is gone.

**Full rotation and recovery** give the account a new root key and **stop every credential**. The same transaction drops
every group wrap; the row stays as a stopped credential (refused, `stale: true` in the list), and one `CredentialStopped`
notice names each. The owner makes a replacement from the API access page: **Create a replacement** takes the groups from
the integrity-checked row, asks for the client's public key, needs the passphrase typed within 10 minutes and the owner's
confirmation, and makes a new credential and revokes the stopped one.

**API** (`/api/v1`, bearer only, paths matched ignoring case). Like the sync API it skips the Origin check and the
session middleware: a cookie sent there is ignored. Its middleware checks the credential before a body is read (64 KiB
limit, 413 above). The credential is checked first, then refusals are charged: per client address and credential for an
existing one with a wrong secret, or revoked or expired (30 per 15 minutes), per client address for malformed or unknown
ones (shared with device credentials, 300 per 15 minutes); past that the answer is 429. An address that has used up the
unknown budget gets 429 before any lookup until its window ends. An unknown id costs the same HKDF as a known one. The
scheme name `Bearer` is matched ignoring case. Accepted requests count against the credential (120 per minute). Data
reads go by the tagged read scopes for which a wrap of the newest epoch is stored, worked out once per request; and every `/api/v1` endpoint answers 401 if it is ever reached without an authenticated caller. `GET me`
returns the credential's id, name, scopes, expiry and those readable groups.

**Reads.** All `GET`; times are microseconds since the Unix epoch, UTC. The OpenAPI document is generated from the
endpoints and checked in as [`docs/openapi/v1.json`](docs/openapi/v1.json); the instance does not serve it. After an
intended API change, run the tests once with `VITALSTREAM_WRITE_OPENAPI=1` and commit the rewritten document. CI fails a
pull request that breaks the document. For a break everyone agreed on, give the pull request the label `api-breaking`
**before** the run: the failure becomes a notice, and the log still lists the changes.

| Endpoint | Returns |
| --- | --- |
| `types` | The readable types that have samples, with their earliest start and latest end |
| `sync-status` | Per readable group: the latest sample end and when that sample was uploaded |
| `samples?type=&fromUs=&toUs=&limit=&cursor=` | Live samples of one type overlapping `[fromUs, toUs)`, by start time (\*) |
| `samples/{uuid}` | One live sample |
| `changes?limit=&cursor=` | Stores and deletes of readable groups since the cursor, oldest first; `hasMore` says if more wait |

(\*) Samples that started before `fromUs` and still run at it (a pregnancy, say) come first, however long ago they
started; a GiST index on each sample's span finds them without reading older history. `sync-status` reports the upload
time of the sample with the latest end, so a late upload of older data does not move it.

**Nothing is decrypted to answer a read.** Records leave sealed, as stored, with the sealed data keys and the group wraps
they need, in the form of a webhook message ([docs/webhooks.md](docs/webhooks.md)). A type of a group without a current wrap
answers 403; a sample of such a group, of another account, or deleted answers 404, so ids cannot be probed. A record above
the upload limit of 64 KiB, or whose nonce, data key or wrap has another size than VS1's, comes without its `ciphertext` and
does not fail the page.
Pages hold 1 to 500 rows (default 100, 400 outside). Each request is charged against a row budget of 10,000 per
credential and minute before anything is read: a page its requested size but at least 8, a single sample 8, `types` and
`sync-status` 100 each; past that the answer is 429. A row uses one unit of its page's charge per started 8 KiB of
ciphertext, and a page ends early (with a cursor) once the next row would not fit, so large samples such as ECGs and
workout routes are readable but a page never loads more ciphertext than its charge pays for. Every read runs in one
read-only snapshot with a statement timeout of 5 seconds.

Cursors are opaque: the position is sealed (XChaCha20-Poly1305 under a key derived from the instance pepper) and bound
to the credential and the query (feed, type and range), so a cursor cannot be read, moved, or used by another
credential, account or query (400). Every query still filters by account and readable groups by itself. The change
cursor always comes back; keep it to ask later what changed since. The feed reads each readable group along its own
index, so rows of groups the credential cannot read are never scanned. Once nothing more is waiting the cursor moves to
the account's newest change, but never past what the change sequence has handed out, so a number set by hand in the
database cannot make it skip later changes. Deletions are kept for 30
days, so a change cursor whose client was last caught up more than 29 days ago answers 410: start again without one.
Replacing the pepper invalidates all cursors: clients then start their change feed from the beginning.

**Reads may rely on the key gate; writes must not.** Reads hand out nothing readable: whoever presents an old credential
still needs its private key, and only gets wraps that key opened before (to cut a holder off from a group's data, revoke
the credential as leaked so the group rotates). A write endpoint gains nothing from keys, so the same restored
row would let a revoked credential write. Write endpoints therefore check the credential's current state against files
the database cannot roll back (see Write queue), never what a key opens.

## Write queue

An API credential with a `write:` scope asks for a sample to be written; the owner's phone fetches it, checks it, asks
its owner where needed, and writes it to HealthKit. The server never writes health data itself.

**Queueing.** `POST /api/v1/writes` with `idempotencyKey` (1 to 64 of `A-Z a-z 0-9 - _ . :`), `type`, `startUs`,
`endUs` (microseconds since the Unix epoch, UTC), `value` and `unit` (and `cycleStart`, true or false, for
`HKCategoryTypeIdentifierMenstrualFlow`: required there, not true for value 5, "none", and refused for every other
type) answers 202 with the write (`id`, `status`,
`tier`, …). The same key with the same request answers 200 with the same write; with a different request 409. Problem
titles are fixed texts: nothing the client sent is echoed.

* **Allow-list.** Only the types in
  [`vs1-writable-types.json`](src/VitalStream.Authentication/Writes/vs1-writable-types.json) can be written, each with
  its one unit (HealthKit syntax), its value range and its longest span; a category type takes one of its listed raw
  values and no unit. Read-only and unsupported types, a wrong unit, a value out of range, a sample starting more than
  30 days ago or ending more than a day ahead get 422. The iOS app mirrors the file and keeps its own table, which wins.
* **Tiers.** Blocked types (insulin delivery, medication dose events and records) are refused at the server, whatever
  the scopes say (422). Restricted types (glucose, blood pressure, carbohydrates, blood alcohol, alcoholic beverages and
  the reproductive group) need a `write:<type>` scope the owner consented to, and the phone asks its owner for every one
  (`every`). Everything else is standard: the first write of a credential and type needs the owner's confirmation on the
  phone (`first_use`); once the phone applied one, later ones are marked `auto`. A `write:<group>` scope covers only the
  group's standard types, never a restricted or blocked one. The phone checks each item against its own tiers and
  refuses one marked weaker.
* **Who may write.** A write is never allowed because of what the presented secret opens. The credential must be listed
  in `VitalStream:Keys:WriteGrantFile`, outside Postgres and its backups: a credential with a write scope is added before
  its row commits, and removed first thing when it is revoked (before the row is even looked up) or its account is reset;
  an hourly sweep also removes grants whose row is missing, revoked, expired or fails its integrity tag. A revoked credential row put
  back in the database, with its old integrity tag, can therefore still read what its old keys open, but cannot write.
  Its scopes must cover the type, and its key epoch must be the account's and the one the manifest anchor records. A
  missing file grants nothing: after losing the data volume, make write credentials again.
* **Which phone.** The write goes to the account's most recently enrolled phone that is paired, not expired, not
  waiting for its owner's confirmation after a reset, and listed with its stored key in the device grant file (see
  Devices), so a device row inserted or revived in the database is never sealed to; without one the answer is 409. It is applied there or not at all.
* **Sealing and signing.** The payload (versioned JSON with the write id, which becomes the HealthKit sync identifier,
  the type, times, value, unit, a menstrual flow's `cycleStart` as 0 or 1, and the consumer's name and credential id for HealthKit metadata) is padded to 64-byte
  buckets and sealed with HPKE to the phone's key (`info = canon("VS1","device",user_id,device_id,write_id)`). The
  queue-signing key signs `canon("VS1","write-item",write_id,user_id,device_id,credential_id,op,type,tier,confirmation,
  SHA-256(hpke_enc‖ciphertext),expires_at_ms)` (vector: [`test/vectors/vs1/write-item.json`](test/vectors/vs1/write-item.json)).
  The phone checks the signature against the key it pinned at pairing, so a row someone put into the database without
  that key is refused. A write expires after 14 days. What the phone must check for every item, including replays of
  rows set back to pending, is listed in [`test/vectors/README.md`](test/vectors/README.md).
* **Limits.** 20 write requests per credential and minute, 2000 queued writes per credential and rolling day (counted in
  the database), and at most 50 writes of one credential waiting for the phone at once, 5 of them of restricted types;
  past any of these the answer is 429.

**Deletes.** `DELETE /api/v1/samples/{uuid}` queues the deletion of a sample that this same credential wrote: one whose
write the phone reported as applied and that then came back in an upload. Any other sample, also one the phone
uploaded itself or another credential wrote, answers 404. The credential still needs a write scope for the type, and the
item goes to the phone that uploaded the sample (409 if it is no longer active); restricted types need confirmation
every time, standard types for the first delete of a credential and type. The optional `Idempotency-Key` header
defaults to one key per sample, so a repeat returns the same write. The phone checks the target's HealthKit metadata
before it deletes anything.

**Status.** `GET /api/v1/writes/{id}` shows a write to the credential that made it, if it holds `writes:read` (403
otherwise); any other id answers 404. `verified` turns true, and `sampleUuid` appears, only once the phone's own sync
shows the write: for a create, a sample with the UUID the phone reported, of the same type, times and phone, uploaded
after the write was queued and not claimed by another write; for a delete, the target's tombstone from that phone. Only
a verified create marks the sample as written by the credential. A write applied but not verified after 24 hours raises
a notice naming the credential (each write is reported once).

**Phone.** `GET /sync/v1/writes` hands the phone up to 20 of its writes that have not expired, shared out round robin
between the consumers that wrote them (each one's oldest first), each leased for 5 minutes (a later fetch hands an unreported one out again). Each carries `id`, `credentialId`, `operation`,
`type`, `tier`, `confirmation`, `expiresAtMs`, `hpkeEnc`, `ciphertext` and `signature`; the phone recomputes the
payload hash, checks the signature against its pinned queue-signing key with its own user and device id, refuses
anything weaker than its own tier table, and opens the payload with its device key. It reports with
`POST /sync/v1/writes/{id}/ack`: `{"outcome":"applied","sampleUuid":…}` for a create, `{"outcome":"applied"}` for a
delete, or `{"outcome":"rejected","reason":…}` with `declined`, `bad-signature`, `not-allowed`, `target-mismatch` or
`failed`. A write is reported once: the same report again answers 204, a different one, one for a write never fetched
or expired 409, another phone's write 404. Writes not applied within 14 days become `Expired`. Finished writes (applied, rejected, expired) are
deleted 30 days after they were queued, like deleted samples' tombstones; their idempotency keys can then be used again. `PUT /sync/v1/consumers/{credentialId}/mute` lets the owner mute a
consumer from the phone: its waiting writes are rejected (`Muted`) and new ones get 403 until
`DELETE …/mute`. Only a phone that may get writes (active and in the device grant file) can fetch, report or mute. A phone waiting for its
owner's confirmation after a reset gets 403.

**Push hint (optional).** Only an instance that holds an APNs key (`VitalStream:Apns:Enabled` and the `APNS_*`
variables; the host does not start when one is missing or malformed, and the message names the variable, never its
value) sends hints; every other instance relies on the phone polling. A phone registers its APNs device token with
`PUT /sync/v1/device/push-token` (`{"token":"<hex>"}`) and removes it with `DELETE`; only a phone that may get
writes (active and in the device grant file) can register one or is ever woken, and the token is bound to the
phone's grant (its hash, outside the database), so a token set in the database alone is never sent to. When a write is queued for it, the
phone gets a silent background notification with the fixed body `{"aps":{"content-available":1},"w":1}`, at most one
every 20 minutes; it says nothing about the write, which the phone fetches over its own sync. Hints are sent from a
bounded in-process queue, never in the request that queues the write, and a token APNs reports as gone is forgotten.

## Container

```bash
docker build -f docker/Dockerfile -t vitalstream .
docker run --read-only --tmpfs /tmp --cap-drop ALL --security-opt no-new-privileges --ulimit memlock=-1 \
  -v vitalstream-data:/var/lib/vitalstream -v "$PWD/vitalstream-keys:/run/secrets/vitalstream-keys:ro" \
  -e ConnectionStrings__VitalStream="Host=db.example.org;Username=vitalstream;Password=..." \
  -e VitalStream__Hosting__PublicOrigin=https://health.example.org \
  -e VitalStream__Hosting__TrustedProxies__0=172.18.0.2 \
  -p 127.0.0.1:8080:8080 vitalstream
```

Replace the example values, and pass the connection string from a secret rather than typing it on a command line. The
named volume holds the setup token until the instance is claimed.
The proxy address is the one the container sees connections come from, which for a proxy
on the Docker host is usually the network's gateway.

The image runs as a non-root user, contains no shell and no secrets, and switches off .NET diagnostics and crash
dumps. It listens on 8080 (public) and 8081 (health), and declares only 8080; never publish 8081. It has no
`HEALTHCHECK`: let your platform probe `/alive` and `/health` on 8081. Also give the container no swap and no core
dumps where your platform allows it.

### On a tailnet

The server needs HTTPS with a certificate the phone trusts, even when only your own devices reach it: passkeys need a
secure context and a host name (not an IP address) as relying party, and the iOS app connects over HTTPS only. Plain
`http://100.x.y.z:port` therefore cannot work. On a [Tailscale](https://tailscale.com) tailnet with MagicDNS and HTTPS
certificates turned on, either:

- run `tailscale serve --bg --https=443 http://127.0.0.1:8080` on the host, which serves the container at
  `https://<machine>.<tailnet>.ts.net` with a valid certificate (another `--https` port works too), or
- fetch a certificate with `tailscale cert <machine>.<tailnet>.ts.net` and terminate TLS in your own reverse proxy.

Either way the proxy terminates TLS: set `VitalStream__Hosting__PublicOrigin` to that `https://…ts.net` address (with
its port, if not 443) and `VitalStream__Hosting__TrustedProxies__0` to the address the server sees the proxy's
connections come from (for a container, usually the Docker network's gateway, as above). The phone needs the Tailscale app connected. In the VitalStream app, choose
"Use my own server" and type the host name, or `host:port` for another port.

### Accounts on your own server

You claim a new server first (see Sign-in): the setup token makes the owner account. After that, a self-hosted server is
invite-only. The owner makes an invite code on the sessions page, and a new person enters it on `/signin` when creating
their passkey. Without a code the page says the server is invite-only and points to this repository. Public sign-up,
for people you did not invite, is a flag (`VitalStream:SignUp:PublicEnabled`, off by default, with limits per client and
per hour). The app reads which of the two a server uses from `GET /auth/instance`.

With `VitalStream:PhoneSetup:Enabled` on, the new person then finishes setup by scanning a QR from the web page with
the app, and the phone makes their keys; there is no passphrase. An account that does not finish within 7 days is
deleted, and its invite stays used, so make a new one. Without the flag, new accounts still use a passphrase. For
reaching the server from a phone, see "On a tailnet" above.

## Deployment

The Helm chart is in [`deploy/chart`](deploy/chart/README.md). Publishing a release `vX.Y.Z` pushes the image
`ghcr.io/zannagh/vitalstream:X.Y.Z` and the chart `oci://ghcr.io/zannagh/charts/vitalstream` of the same version, which
pins that image by digest. Before restoring or upgrading, read the [restore and upgrade runbook](docs/restore.md).

## Security rules for new code

* **Logs:** only the template and a few listed fields are written; see `Logging/AllowedLogFields.cs`. Exception
  messages, scopes and all other values are dropped. Keep templates constant (the build enforces it) and never add a
  field that can hold health data, a secret or client-chosen text.
* **Request log:** `RequestLogMiddleware` writes one Information line per request: method, route template (never the
  path), status and duration. Health probes are Debug: a pod that only receives the kubelet's probes logs nothing at
  Information. To see them, set `Logging__LogLevel__VitalStream.Web.Logging.RequestLogMiddleware=Debug`. Never add the query string, body, headers, user or device
  identifiers, type names or counts to it; `RequestLogTests` checks a query and a body stay out.
* **Key ring:** the data protection keys live only in `VitalStream:Keys:DataProtectionDirectory`, encrypted under a
  key derived from the instance pepper (`DataProtectionSetup`); never in the database or the image.
* **Context data:** every way location or device data leaves or enters asks `ContextSwitch` (flag and anchored
  manifest) when it happens: uploads answer 423, API pages and single samples of those groups answer 423, the change
  feed and webhooks keep only their deletions, and webhooks pass over stored records for good (a marker under the
  row tag). A flag that is on without a vouched manifest is not known: webhooks that carry those groups wait. A new
  way out needs the same check.
* **Canary:** `LogCanaryTests` plants a marker and fails if it shows up in a log, a trace or a response. Add every
  new way of getting data in to it.
* **Traces:** only the tags listed in `Telemetry/SpanAllowListProcessor.cs` are kept, and a span with events or
  links is not exported. Review span names and the processor before adding an activity source.
* **Content-Security-Policy:** no `unsafe-*` and no foreign sources, so pages have no inline script, style element or
  `style` attribute. The one exception to "no foreign sources": with a map tile source set, `/context` alone allows images
  from that one origin. Adding an interactive Blazor render mode needs a reconnect dialog with its own stylesheet (the
  .NET 10 template's `ReconnectModal`), no inline import map without a nonce, `frame-ancestors` set to `'none'` on
  the render mode, and the framework assets switched on again (`RequiresAspNetWebAssets`).
* **Text on pages:** names, device models and anything else a client chose, and later every decrypted value, is
  untrusted. Let Razor encode it; never use `MarkupString` or write HTML from a script. A test searches the sources.
* **Origin check:** state changes and WebSocket handshakes need the instance's own `Origin`. The exemptions are
  `/sync` and `/api`, which take bearer credentials only and never read the session cookie, and Apple's callback and
  notification URLs (see Sign in with Apple). Another exemption needs the same: an explicit rule and no cookie
  authority.

## Conventions

* Style rules live in `.editorconfig` and `.stylecop.json`. They run during the build, and every warning is an error.
* Every C# file starts with the license header from `.editorconfig`.
* Package versions are pinned in `Directory.Packages.props`. After changing them, run `dotnet restore --force-evaluate`
  and commit the updated `packages.lock.json` files.

## CI

The `Main` workflow restores, builds and tests every pull request and every push to `main`, with the version taken
from [GitVersion](https://gitversion.net/). The chart script's tests run on Node's own test runner, without packages:
`node --test "test/js/*.test.mjs"` (Node 22.12 or later). It also builds the container image and smoke-tests it with a read-only
filesystem. On pull requests, `OpenAPI breaking changes` compares `docs/openapi/v1.json` with the target branch's copy
using [oasdiff](https://github.com/oasdiff/oasdiff) and fails on breaking changes. oasdiff runs as its release binary,
pinned by version and the sha256 of its archive, without a token, so the specs are not sent anywhere. The smoke test uses
no bind mounts, so it runs on a runner that is itself a container.
The `CodeQL` workflow scans the C# code once the repository is public.
For a private repository with GitHub code security, set the repository variable `CODEQL_ENABLED` to `true`.

## License

[MIT](LICENSE)
