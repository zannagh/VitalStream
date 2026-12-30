# Sign in with Apple

For operators of a server with accounts that linked an Apple ID earlier.

Off unless `VitalStream:Apple:Enabled` is set. Only an account that already has an Apple account linked can use it.
Linking was offered only to accounts whose keys the server held, and is gone with them: no new link can be made, and the
links made before still sign in. An Apple account that is not linked signs in nowhere, and nothing is created for it.
Each link carries an integrity tag, `HMAC(pepper-derived key, canon("VS1","apple-row",id,user_id,subject,linked_at))`,
checked at every Apple sign-in: a link someone added to the database, or moved to another account there, signs nobody in
(see [passkeys](accounts.md#passkeys) for the upgrade).

## Apple setup

Team `TEAMID` (your Apple Developer team id). The web uses the Services ID
`me.zannagh.vitalstream.web`, grouped under the App ID `me.zannagh.vitalstream`, with the return URL
`https://health.example.org/auth/apple/callback` (your server's public origin and `/auth/apple/callback`) and the
server-to-server notification URL `https://health.example.org/auth/apple/notifications`. `TEAMID` and
`health.example.org` are placeholders: put in your own team id and host in the Apple Developer portal; the server
itself reads the team id from `APPLE_SIGNIN_TEAM_ID` and its origin from its own configuration.
In Kubernetes the four secrets come from the Secret `vitalstream-apple-signin` through `envFrom`; the host reads exactly
`APPLE_SIGNIN_PRIVATE_KEY`, `APPLE_SIGNIN_KEY_ID`, `APPLE_SIGNIN_TEAM_ID` and `APPLE_SIGNIN_SERVICES_ID`, checks them
at start (the key must be a P-256 key, the ids ten letters or digits) and names a bad one without its value.

## Which user is which

An Apple user is identified by the `sub` of its identity token only. Apple documents `sub` as
a "unique, stable string" that "uses the same identifier across all of the apps in the development team", and says
that apps in an app group share the primary app's credentials; so the app and the web should see the same `sub`. If
they did not, nothing bad happens: the app path looks the `sub` up and refuses an unknown one. The email address
(often a private relay address, marked as such) is stored for the owner to see and never used to find or match an
account.

## Web flow

`POST /auth/apple/start` returns Apple's authorization URL: the code flow with `response_mode=form_post`, the email
scope, a random `state` and the SHA-256 of a random nonce. The state, the raw nonce and the purpose (sign-in; a flow
sealed for a link is refused) are sealed into the cookie `__Host-vs_apple` (HttpOnly, Secure, SameSite=None, 10
minutes). Apple posts the result to `/auth/apple/callback`: the callback clears the cookie, opens the sealed state only
with the posted `state`, refuses it if expired or used before, exchanges the code at Apple's token endpoint (client
secret: an ES256 JWT signed with the key, 15 minutes, cached), and checks the identity token (below) against the
Services ID and the nonce. It answers with a redirect to `/?apple=signedin`, `notlinked`, `cancelled` or `refused`.

| Endpoint | Meaning |
| --- | --- |
| `POST /auth/apple/start` | Starts a sign-in with Apple; returns the URL to send the browser to |
| `GET /auth/antiforgery` | An antiforgery token, for the header it names (`X-CSRF-TOKEN`) |
| `POST /auth/apple/callback` | Where Apple posts the authorization (not for pages) |
| `GET /auth/apple` | Whether the account has an Apple account linked, and its address |
| `POST /auth/apple/app/nonce`, `POST /auth/apple/app` | The iOS app's sign-in: a nonce to set on its Apple request, then the identity token with the nonce's handle |
| `POST /auth/apple/notifications` | Apple's server-to-server notifications (see [Notifications](#notifications)); only the event type is logged |

## Identity tokens

RS256 only, with a key from Apple's JWKS (cached; an unknown key id fetches again, at most every
30 seconds; refreshed after 24 hours; RSA keys of at least 2048 bits). `iss` must be `https://appleid.apple.com`, `aud`
exactly the Services ID (web) or the bundle id (app), `exp` in the future, `iat` at most 5 minutes ahead, and the nonce
equal to the one sent. Apple documents no PKCE; the nonce and the cookie-bound state cover what it would.

## Key ring

The sealed state uses a data protection key ring of its own in `VitalStream:Apple:KeyRingDirectory`,
persistent so a restart does not break a sign-in in progress, and encrypted at rest (AES-256-GCM) under a key derived
from the instance pepper, so a copied volume alone does not open it. A key file that is not encrypted that way (a
planted plaintext key, say) is ignored, and a warning names only its key id. It has its own application name; the
host's default data protection (which antiforgery uses) is unchanged. Changing the pepper voids the key ring, which
only drops sign-ins in progress. The app path's nonces use a key held in the process and live 2 minutes.

## Security notes

* Login CSRF: a callback opens only the state sealed in the same browser's cookie, so an attacker's authorization
  posted into a victim's browser is refused. `__Host-` stops sibling subdomains from planting the cookie.
* SameSite: Apple's callback is a cross-site form post, so the correlation cookie must be SameSite=None. It carries no
  authority. The session cookie stays Lax and is not sent to the callback; the sign-in ends the session the browser
  started with through the hash in the sealed state.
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

## Notifications

Apple posts events to `/auth/apple/notifications` as a signed JWT. Each is verified like an
identity token (signature, issuer, audience the bundle id or the Services ID) and refused if its `iat` is more than 10
minutes old. One already acted on, by the SHA-256 of its payload or, when it carries an event time, of its event (type,
user, event time, so the same event signed again counts too), does nothing again; an event without an event time is
deduped on its payload alone; those hashes are kept for an hour in `apple-notifications.json`
next to the manifest anchor file, so a restart does not forget them. Events about an Apple user with a verified link
(a planted, untagged link is ignored):

* `consent-revoked`: the link is removed (Apple then signs nobody in to the account, and no new link can be made), the
  refresh token is forgotten, and the account is signed out everywhere (sessions end, keys are dropped), with a notice.
  Nothing is deleted; the account's data, phones and API credentials stay.
* `account-delete` (and `account-deleted`): the account's deletion is requested exactly as if the owner had asked (see
  [account deletion](accounts.md#account-deletion)), with its 7-day grace, a notice naming Apple, and cancelling by a
  fresh passkey sign-in or a phone. Never at once.
* Anything else is only logged by type.
