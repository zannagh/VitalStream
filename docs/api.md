# Reading your data with the API

An API credential lets a script of yours read your own data from VitalStream without signing in. The data comes
**encrypted**. Only your script's **private key** opens it, and VitalStream never has that key.

This page is the guide; the [README](../README.md) is the reference, and the generated
[OpenAPI document](openapi/v1.json) lists every field.

| | Made by | Job |
| --- | --- | --- |
| **Private key** | you | Opens the data. Never leaves your machine. |
| **Credential** (`vs_…`) | VitalStream | Lets the script ask for data. Opens nothing. |

## Create a credential

1. **Make a key pair** on the machine that runs the script. Take [`receiver.py`](snippets/receiver.py) or
   [`receiver.mjs`](snippets/receiver.mjs) and run one of these:

   ```sh
   python3 receiver.py keygen vitalstream.key
   node receiver.mjs keygen vitalstream.key
   ```

   It saves the private key in `vitalstream.key` and prints the **public** key. `receiver.py words vitalstream.key
   eff_large_wordlist.txt` (or `node receiver.mjs words …`) prints the key's eight words, from the
   [EFF large wordlist](https://www.eff.org/files/2016/07/18/eff_large_wordlist.txt): after a move to phone keys the
   phone asks you to type them back before it approves this key again, and approves only when they match.
2. Sign in and open **API access** in the menu.
3. Enter a name, paste the **public** key, choose the data groups (none is preselected) and an expiry (90 days by default,
   at most 365).
4. This needs a passkey sign-in at most 10 minutes old: sign in again if asked. The server locks the keys of the chosen
   groups to your public key from your unlocked session.
5. **Copy the credential now.** It looks like `vs_<32 hex>_<43 characters>` and is shown once. If you lose it, use
   **Replace with a new secret** on the list: it makes a new credential for the same groups and the public key you paste,
   and then revokes the old one. If revoking fails, the page says so and you revoke it from the list.

Some groups need an extra confirmation each (a tick box per group): reproductive, symptoms, routes and others the form
names. Routes can never be written. A credential made before a group existed does not open it.

The page offers read access only. The credential opens the data groups you chose and nothing else: the choice is enforced
by keys, not only by a setting.

The list shows each credential's name, groups, creation, expiry and last use, never its secret. **Revoke** stops it at once.
If the private key or the credential may have leaked, choose "the secret leaked": it is revoked at once all the same, and
its groups keep their keys. Data it could read stays readable to whoever holds the private key until your iPhone gives the
groups new keys: in the app, under Keys on this iPhone, make a new recovery kit.

A full key replacement or recovery of the account stops every credential. A notice names each, and the list shows them as
stopped with **Create a replacement**. Creation, revocation and the first use from a new network raise a notice too.

## Authenticate

Send the credential as a bearer token on every request:

```
Authorization: Bearer vs_<id>_<secret>
```

Only `/api/v1` accepts it; a cookie sent there is ignored. `GET /api/v1/me` returns the credential's name, groups and
expiry, and is the quickest check that it works.

## Endpoints

All requests are `GET`. Times are microseconds since the Unix epoch, UTC.

| Endpoint | Returns |
| --- | --- |
| `/api/v1/me` | The credential's id, name, scopes, expiry and readable groups |
| `/api/v1/types` | The readable types that have samples, with their earliest start, latest end and newest sample's start |
| `/api/v1/sync-status` | Per readable group (see below for `location` and `device`): the latest sample end and when it was uploaded |
| `/api/v1/samples?type=&fromUs=&toUs=&limit=&cursor=` | Samples of one type overlapping `[fromUs, toUs)`, by start time |
| `/api/v1/samples/{uuid}` | One sample, as a page with one record |
| `/api/v1/changes?limit=&cursor=` | Stores and deletes since the cursor, oldest first |

## What an answer holds

`samples`, `samples/{uuid}` and `changes` answer with `keys` and `records`, in exactly the form of a
[webhook message](webhooks.md#what-arrives). [How a record is opened](webhooks.md#how-a-record-is-opened) explains the steps,
and the files below do them for you. The server does not decrypt anything to answer.

`location` and `device` are read only while the account has [context data](context-data.md) on. Otherwise a page or a
single sample of them answers 423, `types` and `sync-status` leave out their types and groups, and `changes` leaves out
their stored records but still lists their deletions.

A record with `"change": "deleted"` carries only its identity. A stored record without `ciphertext` is too large for the
API, or its stored keys are damaged; the page still comes back.

## What a payload holds

Blood pressure (`HKCorrelationTypeIdentifierBloodPressure`) and food (`HKCorrelationTypeIdentifierFood`) are one sample
each, with `"kind":"correlation"` and a `members` array of `{uuid, type, value, unit}` (`quantityText` instead of
`value` and `unit` for a unit the phone does not know). The members come in the order of their type names, at most 48;
`membersOmitted` says how many more there were. The member samples are also stored as samples of their own types, with
their own uuids.

A heartbeat series (`HKDataTypeIdentifierHeartbeatSeries`, group `vitals`) and a workout route
(`HKWorkoutRouteTypeIdentifier`, group `routes`, which a phone sends only when its owner turned it on) are several samples
of that type: one summary (`"kind":"series"`, `series: {count, chunks, omitted?}`) and up to 64 chunks
(`"kind":"seriesChunk"`, `chunk: {series, index, points}`; `series` is the summary's uuid). All of them carry the series'
own start and end, and every chunk is padded (`pad`) to one size, so nothing but the number of chunks says how long the
series is. A heartbeat point is `[seconds since the series start, 1 if a gap precedes it else 0]`, at most 1000 per chunk.
A route point is `[seconds since the start, latitude, longitude, altitude in metres, horizontal accuracy in metres]`, at
most 500 per chunk. `omitted` counts the points beyond the 64th chunk. The uuids are not HealthKit's: the phone derives
them with a keyed hash whose key is the series' own HealthKit uuid (never sent), so they cannot be matched to the phone's
own and stay the same after a re-pairing. Deleting a series deletes the summary and, with it,
the other live samples of the same device, type, start and end.

## Paging

Lists come in pages of 1 to 500 rows (default 100; a `limit` outside that answers 400). A page that has more behind it
carries a `nextCursor`; send it back unchanged as `cursor` together with the same other parameters. Cursors are opaque,
tied to the credential and the query, and not to be stored for long. `changes` always returns a cursor and a `hasMore`
flag: keep the cursor to ask later what changed since. Deletions are kept 30 days; a change cursor older than that
answers 410, and you start again without one.

## Limits

* 120 requests per minute per credential, and a row budget of 10,000 per minute: a page costs its size (at least 8),
  and large samples (ECGs, workout routes) cost more. Past a limit the answer is 429; wait and retry with a growing delay.
* A wrong secret, or a revoked, expired or unknown credential, answers 401 and counts against a stricter limit of its
  own (30 per 15 minutes); keep a credential that stopped working out of retry loops.
* Every read has a time limit of 5 seconds.

## Examples

| Language | Files | Needs |
| --- | --- | --- |
| Python | [`fetch.py`](snippets/fetch.py), [`receiver.py`](snippets/receiver.py) | the `cryptography` package |
| JavaScript (Node) | [`fetch.mjs`](snippets/fetch.mjs), [`receiver.mjs`](snippets/receiver.mjs) | nothing else |
| C# | [`ApiClient.cs`](snippets/ApiClient.cs), [`WebhookReceiver.cs`](snippets/WebhookReceiver.cs) | the `NSec.Cryptography` package |

The test suite runs all three. For .NET there is also a package,
[`clients/dotnet/VitalStream.Client`](../clients/dotnet/VitalStream.Client) (`VitalStream.Client` 0.1.0 on GitHub Packages): paging, the change
feed, writes, retries on 429 and the opening of records, with the credential kept out of logs, exceptions and
`ToString()`:

```csharp
var client = new VitalStreamClient(
    http,
    new Uri("https://your-server"),
    ApiCredential.Parse(Environment.GetEnvironmentVariable("VITALSTREAM_TOKEN")!),
    ReceiverKey.Parse(File.ReadAllText("vitalstream.key")));
await foreach (var record in client.SamplesAsync("HKQuantityTypeIdentifierStepCount"))
{
    // record.Status is Opened, Deleted, Unavailable or Refused; record.Payload is the JSON when Opened
}
```

Both packages are on GitHub Packages, which needs a token even for reading: a GitHub personal access token (classic)
with the `read:packages` scope, kept in an environment variable. Add the source with
`dotnet nuget add source https://nuget.pkg.github.com/zannagh/index.json --name vitalstream --username YOUR_GITHUB_USER --password "$GITHUB_PACKAGES_TOKEN" --store-password-in-clear-text`
and run `dotnet add package VitalStream.Client --version 0.1.0`. For npm, put
`@zannagh:registry=https://npm.pkg.github.com` and `//npm.pkg.github.com/:_authToken=${GITHUB_PACKAGES_TOKEN}` into
your `.npmrc` and run `npm install @zannagh/vitalstream-client@0.1.0`. The package READMEs have the details.

For Node and browsers, [`clients/typescript`](../clients/typescript) (`@zannagh/vitalstream-client` 0.1.0 on GitHub Packages)
does the same with the same rules:

```js
const client = new VitalStreamClient("https://your-server", ApiCredential.parse(token), ReceiverKey.parse(key));
for await (const record of client.samples("HKQuantityTypeIdentifierStepCount")) {
  // record.status is "opened", "deleted", "unavailable" or "refused"; parsePayload(record) is the JSON when opened
}
``` Keep the credential in an environment variable that a secret manager fills, and the private
key in a file only you can read.

Python:

```python
import os
from fetch import samples

TOKEN, KEY = os.environ["VITALSTREAM_TOKEN"], open("vitalstream.key").read()
for record, payload in samples("https://your-server", TOKEN, KEY, "HKQuantityTypeIdentifierStepCount"):
    ...  # payload is JSON text as bytes, or None
```

JavaScript:

```js
import fs from "node:fs";
import { samples } from "./fetch.mjs";

const key = fs.readFileSync("vitalstream.key", "utf8");
for await (const { record, payload } of samples("https://your-server", process.env.VITALSTREAM_TOKEN, key, "HKQuantityTypeIdentifierStepCount")) {
  // payload is JSON text as a Buffer, or null
}
```

C#:

```csharp
var client = new ApiClient(http, "https://your-server", token, File.ReadAllText("vitalstream.key"));
await foreach (var (record, payload) in client.SamplesAsync("HKQuantityTypeIdentifierStepCount"))
{
    // payload is JSON text as bytes, or null
}
```

A quick check with curl (the answer is encrypted):

```sh
curl -sS -H "Authorization: Bearer $VITALSTREAM_TOKEN" "https://your-server/api/v1/types"
```

On a 429, wait and try again (a retry loop with a growing delay); on a 401 stop and check the credential on the API
access page.

## Safety

* **Never paste or send the private key anywhere.** VitalStream only ever asks for the public key.
* Keep the secret in a secret manager or an environment variable, never in a script, a repository, a chat or a ticket.
  Do not print it in logs or CI output.
* Give each script its own credential with the fewest groups it needs. Names tell you in the list which one a notice is
  about.
* Prefer a short expiry and replace the credential before it ends. A credential that is no longer used should be revoked, not left to expire.
* If the secret or the private key may have leaked, revoke it as leaked at once. Rotate whatever stored it.
* The API is read-only here. Writing samples to your phone needs a credential with a write scope, which this page does not
  make.
* Do not send it to a third party or paste it into a tool you do not run yourself: whoever holds it and the private key can
  read the chosen groups until you revoke it. The server still sees which types and times a script asks for.
