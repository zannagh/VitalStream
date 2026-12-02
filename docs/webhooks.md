# Webhooks

A webhook sends new and deleted records to your server as they arrive. The records are encrypted. The VitalStream server
never opens them to send them; only the webhook's secret does.

## Set one up

1. Sign in, unlock your data and open **Webhooks**.
2. Enter a name and an address that starts with `https://`. Choose the data groups. Nothing is chosen for you.
3. Type your passphrase if asked, then **copy the secret**. It looks like `vsw_<32 hex>_<43 characters>` and is shown once.
4. Choose **Send a test ping** to check the connection.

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
    "accessNonce": "…", "accessCiphertext": "…",
    "groups": [{ "wrapId": "…", "group": "activity", "groupEpoch": 1, "nonce": "…", "ciphertext": "…" }],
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
The key comes from the secret. Then:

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

def handle(headers, body):          # body: the raw bytes
    verify(SECRET, headers, body)   # raises if the message is not genuine
    message = json.loads(body)
    if message["event"] == "records":
        for record, payload in open_records(SECRET, message):
            ...                     # payload is None for a deleted record
```

JavaScript:

```js
import { openRecords, verify } from "./receiver.mjs";

const secret = process.env.VITALSTREAM_WEBHOOK_SECRET;

export function handle(headers, body) {   // body: a Buffer; header names in lower case, as Node gives them
  verify(secret, headers, body);          // throws if the message is not genuine
  const message = JSON.parse(body);
  return message.event === "records" ? openRecords(secret, message) : [];
}
```

C#:

```csharp
var receiver = new WebhookReceiver(Environment.GetEnvironmentVariable("VITALSTREAM_WEBHOOK_SECRET")!);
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

Everything needed is in the message and the secret. `canon(…)` joins fields, each with a 2-byte length before it.

1. **Access key:** `HKDF-SHA256(secret, canon("VS1","kek",credentialId))` opens `accessCiphertext` (XChaCha20-Poly1305).
2. **Group key:** the same HKDF on the access key opens each entry of `groups`.
3. **Data key:** the group key opens each entry of `dataKeys` (HPKE: X25519, HKDF-SHA256, ChaCha20-Poly1305). Check its
   `commitTag`.
4. **Record:** the data key opens `ciphertext` (ChaCha20-Poly1305). Its fields are part of the check, so a changed field
   makes opening fail. Remove the padding: everything from the last `0x80` byte on.

## When sending fails

- The next try comes after 30 seconds, then twice as long each time, at most one hour.
- After 10 failures in a row the webhook pauses and you get a notice. **Resume** continues where it stopped.
- Deletions are kept 30 days. A webhook that was behind for 29 days sends a `resync` first.
- A paused webhook sends no records, and what you asked to send again is cancelled. A test ping still works.
- Redirects are never followed. The address must be public: private, local and cloud-internal addresses are refused at
  every try.
- The log (status, tries, duration) is kept 7 days. Message bodies are never stored.
- Limits per account: 10 webhooks, 60 tries a minute, 1 GiB a day, 10 pings or resends a minute, 50 new webhooks or
  secrets a day (10 per webhook).

## Automate it

A script or an agent can set up webhooks with a **management key**. Make one under **Webhooks > Let a script or agent set
them up**. It looks like `vsm_…`, is shown once, and lasts 24 hours unless you choose otherwise (at most 7 days).

You choose what it may do (make and change webhooks, read delivery logs) and which groups its webhooks may send. It
**cannot** read data, make keys, change your account or delete data. It sees only webhooks whose groups are all on its
list. The exact request and answer formats are in [`openapi/v1.json`](openapi/v1.json).

| Request | Does |
| --- | --- |
| `GET /api/v1/webhooks` | List |
| `POST /api/v1/webhooks` | Create. **The answer holds the secret, once.** |
| `GET /api/v1/webhooks/{id}` | Show one |
| `PUT /api/v1/webhooks/{id}/groups` | Change its groups. **Makes a new secret.** |
| `POST /api/v1/webhooks/{id}/rotate` | New secret |
| `POST /api/v1/webhooks/{id}/pause` and `/resume` | Pause and resume |
| `POST /api/v1/webhooks/{id}/ping` | Test ping |
| `DELETE /api/v1/webhooks/{id}` | Delete |
| `GET /api/v1/webhooks/{id}/deliveries` | Delivery log of the last 7 days |
| `POST /api/v1/webhooks/{id}/deliveries/{deliveryId}/redeliver` | Send again |

Create one, with the key in an environment variable. The answer goes to a file only you can read, not to the screen:

```sh
umask 077
curl -sS --fail -X POST "https://your-server/api/v1/webhooks" \
  -H "Authorization: Bearer $VITALSTREAM_MANAGEMENT_KEY" -H "Content-Type: application/json" \
  -d '{"name":"Home server","url":"https://hooks.example.com/vitalstream","groups":["activity","sleep"]}' \
  -o webhook.json
```

Test it, then look at the log:

```sh
ID=$(jq -r .id webhook.json)
curl -sS --fail -X POST -H "Authorization: Bearer $VITALSTREAM_MANAGEMENT_KEY" "https://your-server/api/v1/webhooks/$ID/ping"
curl -sS --fail -H "Authorization: Bearer $VITALSTREAM_MANAGEMENT_KEY" "https://your-server/api/v1/webhooks/$ID/deliveries"
```

Answers: 400 wrong input, 401 wrong or ended key, 403 not allowed for this key, 404 no such webhook (or not yours to see),
409 not possible right now, 422 too many webhooks, 429 too many requests.

### Recipe for an agent

Copy this into the agent's instructions:

```text
Set up a VitalStream webhook. The management key is in the environment variable VITALSTREAM_MANAGEMENT_KEY.
Never print the key or the webhook secret, and never put them in code, logs, commits or chat.
1. GET /api/v1/webhooks. If one with the same address exists, ask before you make another.
2. POST /api/v1/webhooks with name, url (https only) and groups. Use only the groups I named.
3. Move "secret" from the answer straight into the receiver's secret store as VITALSTREAM_WEBHOOK_SECRET.
4. Install docs/snippets/receiver.py, receiver.mjs or WebhookReceiver.cs. Check the signature before reading the body.
5. POST /api/v1/webhooks/{id}/ping, wait 10 seconds, GET /api/v1/webhooks/{id}/deliveries.
   Done when the ping is "delivered". Otherwise report "failure" and "httpStatus", and change nothing else.
On 401 stop: the key ended. On 403 stop and tell me which group or right is missing. On 429 wait a minute.
Do not delete, pause or rotate webhooks you did not make.
```

### When a management key ends

- **Expired or revoked:** its webhooks keep sending.
- **Revoked as leaked:** every webhook it made, or gave a new secret, is stopped for good. Their groups get new keys.
- **Full key replacement or account recovery:** it stops, like every other key.

## Settings for the operator

| Setting | Default | Meaning |
| --- | --- | --- |
| `VitalStream:Webhooks:Deliver` | `true` | `false` stops all sending; messages wait |
| `VitalStream:Webhooks:AllowedPorts` | 443, 8443 | Ports an address may use |
| `VitalStream:Webhooks:BlockedNetworks` | none | More networks to refuse, for example your own public range (`203.0.113.0/24`) |

## Keys and leaks

- **New secret** retires the old one. Messages sent afterwards need the new one.
- **The secret leaked?** Choose **Delete it, the secret leaked**. Its data groups get new keys, so it cannot open data
  stored from then on. Data it could already open stays open to whoever has it.
- A full key replacement or account recovery stops every webhook. **Create a replacement secret** starts it again.
- The secret opens health data. Keep it in a secret manager, and never in code, logs or chats.
- The receiver and anyone between can see which record types changed and when, but not their content.
