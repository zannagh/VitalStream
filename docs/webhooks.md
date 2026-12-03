# Webhooks

A webhook sends new and deleted records to your server as they arrive. The records are encrypted. Only your server's
**private key** opens them, and VitalStream never has that key.

Two separate things, for two jobs:

| | Made by | Job |
| --- | --- | --- |
| **Private key** | you | Opens the data. Never leaves your server. |
| **Signing secret** (`vsw_…`) | VitalStream | Proves a message came from VitalStream. Opens nothing. |

## Set one up

1. **Make a key pair** on your server, with one of the files under [Code you can copy](#code-you-can-copy):
   `python3 receiver.py keygen receiver.key` or `node receiver.mjs keygen receiver.key`.
   It saves the private key in `receiver.key` and prints the public key.
2. Sign in, unlock your data and open **Webhooks**.
3. Enter a name, an address that starts with `https://`, and the **public** key. Choose the data groups. Nothing is chosen
   for you.
4. Type your passphrase if asked, then **copy the signing secret**. It looks like `vsw_<32 hex>_<43 characters>` and is
   shown once.
5. Choose **Send a test ping** to check the connection.

A webhook sends only what changes after you made it. It does not expire unless you choose an expiry. If it delivers
nothing for 90 days, you get a notice.

## What arrives

A `POST` with a JSON body and these headers:

| Header | Meaning |
| --- | --- |
| `X-VitalStream-Event` | `records`, `ping` or `resync` |
| `X-VitalStream-Delivery` | The message id. A retry has the same id. |
| `X-VitalStream-Timestamp` | When this try was signed, in seconds since 1970 |
| `X-VitalStream-Signature` | `v1=` and the signature in hex |

Answer with any 2xx status within 10 seconds. Answer first and work afterwards if your work takes long.

```json
{
  "version": 1,
  "event": "records",
  "webhookId": "…",
  "deliveryId": "…",
  "keys": {
    "userId": "…", "credentialId": "…", "keyEpoch": 1,
    "groups": [{ "wrapId": "…", "group": "activity", "groupEpoch": 1, "enc": "…", "ciphertext": "…" }],
    "dataKeys": [{ "id": "…", "group": "activity", "groupEpoch": 1, "enc": "…", "wrapped": "…", "commitTag": "…" }]
  },
  "records": [
    { "change": "stored", "seq": 41, "uuid": "…", "type": "…", "group": "activity", "startUs": 0, "endUs": 0,
      "sourceId": "…", "payloadVersion": 1, "dataKeyId": "…", "nonce": "…", "ciphertext": "…" },
    { "change": "deleted", "seq": 42, "uuid": "…", "type": "…", "group": "activity" }
  ]
}
```

- Byte values are base64. Times are microseconds since 1970, UTC.
- `resync` has no records. It means deletions may have been missed. **Drop every record this webhook sent you.** All that
  still exist come again in the next messages.
- A ping has no `keys` and no `records`. Ignore fields you do not know.
- A message holds at most 200 records. Messages of a webhook come one at a time and in order.
- `deleted` means: remove the record with that `uuid`. A record you have never seen can be deleted too.
- **The same record can arrive twice** (after a retry or a resend). Use `uuid` and keep the highest `seq`.

## Check the signature first

The signature is `HMAC-SHA256(key, delivery id + "." + timestamp + "." + body)`. Use the body bytes exactly as received.
The key comes from the signing secret: `HKDF-SHA256(secret, canon("VS1","webhook-sign",id))`, where the id is the first part
of the secret. Then:

1. Compare the signature in constant time. Refuse the message if it differs.
2. Refuse it if the timestamp is more than 5 minutes off.
3. Remember message ids you finished for 10 minutes, and answer a repeat with 200 without doing the work again.

## Code you can copy

Each file checks the signature and opens the records. The test suite runs all three against
[`test/vectors/vs1/webhook-delivery.json`](../test/vectors/vs1/webhook-delivery.json).

| Language | File | Needs |
| --- | --- | --- |
| Python | [`receiver.py`](snippets/receiver.py) | the `cryptography` package |
| JavaScript (Node) | [`receiver.mjs`](snippets/receiver.mjs) | nothing else |
| C# | [`WebhookReceiver.cs`](snippets/WebhookReceiver.cs) | the `NSec.Cryptography` package |

Python:

```python
import json, os
from receiver import open_records, verify

SECRET = os.environ["VITALSTREAM_WEBHOOK_SECRET"]
PRIVATE_KEY = open("receiver.key").read()

def handle(headers, body):          # body: the raw bytes
    verify(SECRET, headers, body)   # raises if the message is not genuine
    message = json.loads(body)
    if message["event"] == "records":
        for record, payload in open_records(PRIVATE_KEY, message):
            ...                     # payload is None for a deleted record
```

JavaScript:

```js
import fs from "node:fs";
import { openRecords, verify } from "./receiver.mjs";

const secret = process.env.VITALSTREAM_WEBHOOK_SECRET;
const privateKey = fs.readFileSync("receiver.key", "utf8");

export function handle(headers, body) {   // body: a Buffer; header names in lower case, as Node gives them
  verify(secret, headers, body);          // throws if the message is not genuine
  const message = JSON.parse(body);
  return message.event === "records" ? openRecords(privateKey, message) : [];
}
```

C#:

```csharp
var receiver = new WebhookReceiver(
    Environment.GetEnvironmentVariable("VITALSTREAM_WEBHOOK_SECRET")!, File.ReadAllText("receiver.key"));
receiver.Verify(delivery, timestamp, signature, body, DateTimeOffset.UtcNow); // throws if the message is not genuine
var message = JsonDocument.Parse(body).RootElement;
if (message.GetProperty("event").GetString() == "records")
{
    foreach (var (record, payload) in receiver.Open(message))
    {
        // payload is null for a deleted record
    }
}
```

## How a record is opened

Everything needed is in the message and the private key. `canon(…)` joins fields, each with a 2-byte length before it.
Locked keys use HPKE (RFC 9180): X25519, HKDF-SHA256, ChaCha20-Poly1305.

1. **Group key:** the private key opens each entry of `groups`, with `info = canon("VS1", "receiver-wrap", userId, wrapId,
   credentialId, keyEpoch, group, groupEpoch)`.
2. **Data key:** the group key opens each entry of `dataKeys`, with `info = canon("VS1", "dek", userId, group,
   groupEpoch)`. Check its `commitTag`.
3. **Record:** the data key opens `ciphertext` (ChaCha20-Poly1305). Its fields are part of the check, so a changed field
   makes opening fail. Remove the padding: everything from the last `0x80` byte on.

## When sending fails

- The next try comes after 30 seconds, then twice as long each time, at most one hour.
- After 10 failures in a row the webhook pauses and you get a notice. **Resume** continues where it stopped.
- Deletions are kept 30 days. A webhook that was behind for 29 days sends a `resync` first.
- Your pause holds until **you** resume it. It is also recorded outside the database, so nobody who can only edit the
  database undoes it.
- A webhook starts with what changes after it was made. Someone who can edit the database could still make it send older
  records: a record that is deleted and put back counts as a new change. They could also make it send records again. Both
  only ever go to the same receiver, locked to its key, and only for the groups it may have.
- A paused webhook sends no records, and what you asked to send again is cancelled. A test ping still works.
- Redirects are never followed. The address must be public: private, local and cloud-internal addresses are refused at
  every try.
- The log (status, tries, duration) is kept 7 days. Message bodies are never stored.
- Limits per account: 10 webhooks, 60 tries a minute, 1 GiB a day, 10 pings or resends a minute, 50 new webhooks or
  secrets a day (10 per webhook).

## Settings for the operator

| Setting | Default | Meaning |
| --- | --- | --- |
| `VitalStream:Webhooks:Deliver` | `true` | `false` stops all sending; messages wait |
| `VitalStream:Webhooks:AllowedPorts` | 443, 8443 | Ports an address may use |
| `VitalStream:Webhooks:BlockedNetworks` | none | More networks to refuse, for example your own public range (`203.0.113.0/24`) |

## Keys and leaks

- **New secret** retires the old one. You can give a new public key at the same time.
- **The private key leaked?** Choose **Delete it, its private key leaked**. **All** your data groups get new keys, also the
  ones this webhook never had: it may have had more groups before, and the database alone cannot prove that it did not.
  The leaked key cannot open data stored from then on. Data it could already open stays open to whoever has it.
- **Deleted means deleted.** It is recorded outside the database, so a webhook or key put back from a backup stays dead.
- **Deleting answers "could not be finished"?** Unlock and try again. If it stays, someone changed the database: replace
  all your keys (a full key replacement), which stops every webhook.
- **The server's record file is lost or damaged?** Then nothing is sent, made, renewed or resumed until it is repaired.
- **Never go back to an older version of VitalStream** without reading the [restore guide](restore.md): it forgets pauses,
  deletions and leaked management keys.
- **Only the signing secret leaked?** Make a new secret. No data is exposed, but someone could fake messages to you.
- **You lost the private key?** VitalStream cannot help: make a new key pair and a new secret. Old messages stay closed.
- A full key replacement or account recovery stops every webhook. **Create a replacement secret** starts it again.
- Keep the private key in a file only your server can read. Never put it in code, logs or chats.
- The receiver and anyone between can see which record types changed and when, but not their content.
