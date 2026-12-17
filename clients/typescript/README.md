# @zannagh/vitalstream-client

Client for the VitalStream API and webhooks in Node 20.19+ and browsers. Records arrive sealed (suite VS1);
this package opens them with your own private key, which never leaves your machine. Pure JavaScript cryptography
(`@noble/curves`, `@noble/ciphers`, `@noble/hashes`, pinned), no Node built-ins, ESM only.

## Install

The package is on GitHub Packages, which needs a token even for reading: a GitHub personal access token (classic) with
the `read:packages` scope. Point the `@zannagh` scope at that registry in your project's or user's `.npmrc`, and
read the token from an environment variable instead of writing it into a file you commit:

```ini
@zannagh:registry=https://npm.pkg.github.com
//npm.pkg.github.com/:_authToken=${GITHUB_PACKAGES_TOKEN}
```

```sh
npm install @zannagh/vitalstream-client@0.1.0
```

## Reading with an API credential

```js
import { ApiCredential, ReceiverKey, VitalStreamClient, parsePayload } from "@zannagh/vitalstream-client";

const client = new VitalStreamClient(
  "https://your-server",
  ApiCredential.parse(process.env.VITALSTREAM_TOKEN),
  ReceiverKey.parse(fs.readFileSync("vitalstream.key", "utf8")),
);

for await (const record of client.samples("HKQuantityTypeIdentifierStepCount")) {
  // record.status: "opened" (parsePayload(record) is the JSON), "deleted", "unavailable" or "refused"
}

// The change feed: keep the cursor of each page you handled; start over on ChangeCursorExpiredError.
for await (const page of client.changes(savedCursor)) {
  handle(page.records);
  savedCursor = page.nextCursor;
}
```

Also `me()`, `types()`, `syncStatus()`, `sample(uuid)`, and with a write scope `write()`, `getWrite()` and
`deleteSample()`. A 429 is retried with a growing delay (`maxRetries`, `firstRetryDelayMs`, `maxRetryDelayMs`); a 401
never is. Redirects are not followed, so the credential goes only to the address you gave. That address must use
https (plain http only for localhost) and hold no query, fragment, user name or password. A failure without an answer
(network, redirect) is a `VitalStreamApiError` with status 0 and the fetch error as `cause`; an abort through the
`signal` argument rejects with the signal's reason, also while waiting to retry. Errors are
`VitalStreamApiError` with the status and name the path, never the query or the credential. The answer types are
generated from `docs/openapi/v1.json`.

## Managing webhooks with a management key

```js
const manager = new WebhookManagementClient(
  "https://your-server",
  ManagementKey.parse(process.env.VITALSTREAM_MANAGEMENT_KEY),
  ReceiverKey.parse(fs.readFileSync("agent.key", "utf8")),
);
const created = await manager.create({ name: "Home server", url: "https://hooks.example.com/in", receiverPublicKey, groups: ["activity"] });
// created.secret.reveal() is the signing secret, shown once: move it into the receiver's secret store.
```

The account's phone holds the group keys: the webhook is made without any and sends nothing until the owner approves it
on the phone, after comparing the receiver key's eight words.

## Webhooks

```js
import fs from "node:fs";
import { ReceiverKey, WebhookReceiver, WebhookRejectedError, WebhookSecret, parsePayload } from "@zannagh/vitalstream-client";

// One receiver per process: it remembers finished message ids (in memory unless you pass a shared `seen` store).
const receiver = new WebhookReceiver(
  WebhookSecret.parse(process.env.VITALSTREAM_WEBHOOK_SECRET),
  ReceiverKey.parse(fs.readFileSync("receiver.key", "utf8")),
);

export function handle(headers, body) { // body: the raw bytes (Buffer or Uint8Array), exactly as received
  const received = receiver.receive(headers, body); // throws WebhookRejectedError: answer 401 and do nothing
  if (!received.isRepeat) {
    for (const record of received.records) {
      // record.status: "opened" (parsePayload(record) is the JSON), "deleted", "unavailable" or "refused"
    }
    receiver.complete(received); // after the work: a repeat of this message then comes back with isRepeat
  }
}
```

`headers` may be Node's header object, a fetch `Headers`, or a function from name to value.

Records come only with keys locked to this webhook's credential. The account is the one of the first message whose
group key opens, unless you pass `userId`; that pin lives in the receiver instance, so keep one per process or pass
`userId`. A record that does not verify, is malformed, or comes with other keys is `"refused"`, and the others still
open. A type that the server's list puts in another group is refused; a type the package does not know yet opens, bound
to the group of its seal.

`ReceiverKey.generate()` makes a key pair: paste `publicKey` into VitalStream and keep `exportPrivateKey()` in a file
only you can read. Neither a key nor a secret appears in `String()`, `util.inspect`, `JSON.stringify` or an error
message. That protects logs, not a debugger: browser DevTools show private (`#`) fields of an object you inspect there.

`words()` gives the public key's eight words. Once your account's keys move to your phone, the phone asks you to approve
each API key and webhook again and asks you to type this key's eight words back, as your key prints them. The phone
approves only when they match: a server could otherwise put a key of its own in the list.

## What the seal does and does not prove

VS1 keeps the content **confidential**: the server never holds a key that opens it. It does **not** prove to you that
a record is authentic against the server: the server can hold back records, send old ones again, or pass on records
that anyone holding the group's key sealed, such as another receiver or an agent with that group. The signature of a
webhook proves only that VitalStream sent the message.

See `docs/webhooks.md` and `docs/api.md` in the repository for the formats.

## Changes

### Next release

- **Breaking:** `WebhookManagementClient.rotate()` is gone: the server answers a new secret with `409 phone_keys`.
  Delete the webhook and make a new one.
- **Breaking:** `create()` no longer seals group keys for the receiver. It throws before anything is made when
  `GET /webhooks/keys` does not answer `awaitsPhone`. The agent's key (`agentKey`) is no longer used.
