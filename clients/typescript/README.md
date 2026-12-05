# @zannagh/vitalstream-client

Client for VitalStream webhooks (and, next, the API) in Node 20.19+ and browsers. Records arrive sealed (suite VS1);
this package opens them with your own private key, which never leaves your machine. Pure JavaScript cryptography
(`@noble/curves`, `@noble/ciphers`, `@noble/hashes`, pinned), no Node built-ins, ESM only. Not on npm yet.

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
message.

## What the seal does and does not prove

VS1 keeps the content **confidential**: the server never holds a key that opens it. It does **not** prove to you that
a record is authentic against the server: the server can hold back records, send old ones again, or pass on records
that anyone holding the group's key sealed, such as another receiver or an agent with that group. The signature of a
webhook proves only that VitalStream sent the message.

See `docs/webhooks.md` and `docs/api.md` in the repository for the formats.
