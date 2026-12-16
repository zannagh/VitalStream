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
- `location` and `device` records are sent only while the account has context data on. While it is off, the webhook
  passes over those that are stored, also in a message that waits for a retry, and never sends them later: not when it
  is turned on again and not after a `resync`. Records stored after it is on again do come. Their deletions still
  arrive. Health records are not affected. If the server cannot confirm the switch (its signed key list does not
  match), a webhook with those groups waits until it can, and passes nothing over. It sends no records until then,
  health records and deletions included; the Webhooks page says so, and the management API shows
  `"waitingFor": "context-unconfirmed"`.
- **Location records.** A webhook with the `location` group picks which it gets, by record type: `visit`
  (`VitalStreamContextVisit`: arrived, left), `move` (`VitalStreamContextLocation`: significant change, leaving an
  area, Wi-Fi fix), `track` (`VitalStreamContextTrack`: points of an activity) and `workout`
  (`VitalStreamContextWorkout`: where a workout with a route started and ended). The default for a new webhook is
  `visit`, `move` and `workout`, no track points. Set it with `locationEvents` when making the webhook (also from a
  management key) and change it on the Webhooks page.
  - Webhooks made **before `workout` existed do not get it** until their owner adds it: their receivers were written
    without the type, and a choice only ever widens with the owner's passphrase. Adding it works forward like any
    other type.
  - A change works **from then on**. Records passed over are never sent later: not after a retry, not after a `resync`.
    A type chosen again comes only for records stored after the change. Deletions always arrive.
  - A webhook gets **no finer data than the phone records**. A phone on Battery saver records no track points, and the
    server does not know the phone's setting.
  - Track points arrive **with the phone's sync**, already in batches, never live.
  - `collectMinutes` (0 to 30, only with `track`) holds a message until its oldest record waited that long, unless it is
    full. It holds the **whole message**, health records and deletions included, not only track points. It saves
    messages, not data.
  - Adding a type on the Webhooks page needs a passkey sign-in at most 10 minutes old; leaving one out does not.
  - The choice decides what is sent, not what the webhook's key could open: the receiver still gets the whole
    `location` group key.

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

### The .NET package

[`clients/dotnet/VitalStream.Client`](../clients/dotnet/VitalStream.Client) (not on NuGet yet) does all three steps:
it checks the signature and the age, opens the records, and answers a repeat of a finished message without the work.

```csharp
var receiver = new WebhookReceiver(
    WebhookSecret.Parse(Environment.GetEnvironmentVariable("VITALSTREAM_WEBHOOK_SECRET")!),
    ReceiverKey.Parse(File.ReadAllText("receiver.key"))); // keep one per process: it remembers finished ids

var received = receiver.Receive(name => request.Headers[name], body); // throws WebhookRejectedException
if (!received.IsRepeat)
{
    foreach (var record in received.Records)
    {
        // record.Status: Opened (record.Payload), Deleted, Unavailable or Refused
    }

    receiver.Complete(received);
}
```

Several instances behind a load balancer pass a shared `ISeenDeliveries`.

### The TypeScript package

[`clients/typescript`](../clients/typescript) (`@zannagh/vitalstream-client`, not on npm yet) does the same in Node
and in browsers: `new WebhookReceiver(WebhookSecret.parse(secret), ReceiverKey.parse(key)).receive(headers, body)`,
then `complete(received)` after the work. Its README has the full example.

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
- After 10 failures in a row the webhook pauses and you get a notice. A management key can resume it
  (`POST /api/v1/webhooks/{id}/resume`); it continues where it stopped.
- Deletions are kept 30 days. A webhook that was behind for 29 days sends a `resync` first.
- Your own pause holds: neither a management key nor an approval from your phone undoes it. It is also recorded outside
  the database, so nobody who can only edit the database undoes it. The web cannot resume a webhook: delete it and make
  a new one.
- A webhook starts with what changes after it was made. Someone who can edit the database could still make it send older
  records: a record that is deleted and put back counts as a new change. They could also make it send records again. Both
  only ever go to the same receiver, locked to its key, and only for the groups it may have.
- A paused webhook sends no records, and what you asked to send again is cancelled. A test ping still works.
- Redirects are never followed. The address must be public: private, local and cloud-internal addresses are refused at
  every try.
- The log (status, tries, duration) is kept 7 days. Message bodies are never stored.
- Limits per account: 10 webhooks, 60 tries a minute, 1 GiB a day, 10 pings or resends a minute, 50 new webhooks or
  secrets a day (10 per webhook).

## Automate it

A script or an agent can set up webhooks with a **management key**. The agent has its own key pair. VitalStream locks the
group keys to the agent's public key, and the agent locks them again for each webhook's receiver. VitalStream can open
neither.

1. The agent makes a key pair: `python3 receiver.py keygen agent.key`. It prints the public key.
2. You open **Webhooks > Let a script or agent set them up**, paste that public key, and choose what the agent may do
   (make and change webhooks, read delivery logs), which groups its webhooks may send, and for how long: 24 hours unless you
   choose otherwise, at most 7 days.
3. You give the agent the management key (`vsm_…`). It is shown once.

The key **cannot** make other keys, change your account or delete data, and no data request accepts it. It sees only
webhooks whose groups are all on its list. The exact formats are in [`openapi/v1.json`](openapi/v1.json).

A key that only reads delivery logs gets no group keys.

**If your keys are on your phone** (you moved them there): the management key holds no group keys, and `GET
/api/v1/webhooks/keys` says `"awaitsPhone": true`. The agent makes each webhook without `wraps`, and it sends nothing
until you approve it in VitalStream on your phone, after comparing its eight words with the ones the receiver's key
pair printed. The phone tells you an agent made it, and with which management key. Approve it within 7 days.
`manage.py` and the client packages do this on their own; giving a webhook a new secret is not possible then.

**Be aware:** an agent that makes webhooks holds the group keys you give it, so it could open records of those groups if it also got hold of
the encrypted records. Give it only the groups it needs.

| Request | Does |
| --- | --- |
| `GET /api/v1/webhooks/keys` | The group keys, locked to the agent |
| `GET /api/v1/webhooks` and `/{id}` | List, show one |
| `POST /api/v1/webhooks` | Create. **The answer holds the signing secret, once.** |
| `POST /api/v1/webhooks/{id}/rotate` | New signing secret. Can change the receiver's public key and the groups too. |
| `POST /api/v1/webhooks/{id}/pause` and `/resume` | Pause and resume. 409 when you paused it yourself, or while it waits for your phone. |
| `POST /api/v1/webhooks/{id}/ping` | Test ping |
| `DELETE /api/v1/webhooks/{id}` | Delete |
| `GET /api/v1/webhooks/{id}/deliveries` | Delivery log of the last 7 days |
| `POST /api/v1/webhooks/{id}/deliveries/{deliveryId}/redeliver` | Send again |

Creating one and making a new secret need locked group keys. [`manage.py`](snippets/manage.py) does that, and so does
`WebhookManagementClient` of the .NET and TypeScript packages:

```sh
python3 manage.py --server https://your-server --agent-key agent.key --name "Home server" \
  --url https://hooks.example.com/vitalstream --public-key "$RECEIVER_PUBLIC_KEY" \
  --groups activity,sleep --secret-file webhook.secret
```

It prints the webhook's id and saves the signing secret in a file only you can read. Everything else works with curl:

```sh
curl -sS --fail -X POST -H "Authorization: Bearer $VITALSTREAM_MANAGEMENT_KEY" "https://your-server/api/v1/webhooks/$ID/ping"
curl -sS --fail -H "Authorization: Bearer $VITALSTREAM_MANAGEMENT_KEY" "https://your-server/api/v1/webhooks/$ID/deliveries"
```

To write your own client: open each entry of `keys.groups` as in [How a record is opened](#how-a-record-is-opened), step 1.
Pick a new random `credentialId` and `wrapId`s. Lock every epoch of every chosen group to the receiver's public key with the
same `info`, using your new ids. Send them as `wraps`.

Answers: 400 wrong input, 401 wrong or ended key, 403 not allowed for this key, 404 no such webhook (or not yours to see),
409 a group's keys changed or an id is taken (fetch the keys again and retry), 422 too many webhooks, 429 too many requests.

### Recipe for an agent

Copy this into the agent's instructions:

```text
Set up a VitalStream webhook. The management key is in the environment variable VITALSTREAM_MANAGEMENT_KEY.
Never print a key or secret, and never put one in code, logs, commits or chat. Never send a private key anywhere.
1. If you have no key pair: python3 receiver.py keygen agent.key. Give me the public key it prints, and wait.
2. On the receiving server: python3 receiver.py keygen receiver.key. Note the public key it prints.
3. GET /api/v1/webhooks. If one with the same address exists, ask before you make another.
4. Run manage.py with the receiver's public key and only the groups I named. With location, pass
   --location-events as I said (visit, move, track); leave it out if I said nothing.
5. Move the signing secret into the receiver's secret store as VITALSTREAM_WEBHOOK_SECRET.
6. Install receiver.py, receiver.mjs or WebhookReceiver.cs. Check the signature before reading the body.
7. POST /api/v1/webhooks/{id}/ping, wait 10 seconds, GET /api/v1/webhooks/{id}/deliveries.
   Done when the ping is "delivered". Otherwise report "failure" and "httpStatus", and change nothing else.
On 401 stop: the key ended. On 403 stop and tell me which group or right is missing. On 429 wait a minute.
Do not delete, pause or rotate webhooks you did not make. Delete agent.key when you are done.
```

### When a management key ends

- **Expired or revoked:** its webhooks keep sending.
- **Revoked as leaked:** every webhook it made, or gave a new secret or public key, is stopped for good. **All**
  your data groups get new keys, also if the key could only read logs. A new secret from you does not change that while the public key stays the same. A **new public key** from you
  does, unless the key made the webhook.
- **Full key replacement or account recovery:** it stops, like every other key.

## Settings for the operator

| Setting | Default | Meaning |
| --- | --- | --- |
| `VitalStream:Webhooks:Deliver` | `true` | `false` stops all sending; messages wait |
| `VitalStream:Webhooks:AllowedPorts` | 443, 8443 | Ports an address may use |
| `VitalStream:Webhooks:BlockedNetworks` | none | More networks to refuse, for example your own public range (`203.0.113.0/24`) |

## Keys and leaks

- **The private key leaked?** Choose **Delete it, its private key leaked**. **All** your data groups get new keys, also the
  ones this webhook never had: it may have had more groups before, and the database alone cannot prove that it did not.
  The leaked key cannot open data stored from then on. Data it could already open stays open to whoever has it.
- **Deleted means deleted.** It is recorded outside the database, so a webhook or key put back from a backup stays dead.
- **Deleting answers "could not be finished"?** If the webhook is still listed, unlock and try again. If that does not
  help, or it left the list anyway (a notice then says so), someone changed the database: replace all your keys (a full
  key replacement), which stops every webhook.
- **Someone pointed a webhook at another key in the database?** Deleting it leaves that API key, or the webhook the key
  belongs to, alone. Deleting it as leaked ends that one too, because you were shown its key.
- **The server's record file is lost or damaged?** Then nothing is sent, made, renewed or resumed until it is repaired.
- **Never go back to an older version of VitalStream** without reading the [restore guide](restore.md): it forgets pauses,
  deletions and leaked management keys.
- **Only the signing secret leaked?** Delete the webhook and make a new one. No data is exposed, but someone could fake
  messages to you.
- **You lost the private key?** VitalStream cannot help: make a new key pair and a new webhook. Old messages stay closed.
- A key change on your phone pauses every webhook until your phone approves it again; one not approved within 7 days
  stops.
- Keep the private key in a file only your server can read. Never put it in code, logs or chats.
- The receiver and anyone between can see which record types changed and when, but not their content.
