# Reading your data with the API

An API credential lets a script of yours read your own data from VitalStream without signing in. This page is the
guide; the [README](../README.md) (API credentials, REST read API) is the reference, and the generated
[OpenAPI document](openapi/v1.json) lists every field.

## Create a credential

1. Sign in, unlock your data, and open **API access** in the menu.
2. Give it a name (the script that will use it), choose the data groups it may read (none is preselected), and an
   expiry (90 days by default, at most 365).
3. Confirm with your passphrase when asked. The page needs it typed within the last 10 minutes, because the server
   wraps the keys of the chosen groups for the new credential from your unlocked session.
4. **Copy the credential now.** It looks like `vs_<32 hex>_<43 characters>` and is shown once. The server does not store
   it and cannot show it again. If you lose it, use **Replace with a new secret** on the list: it makes a new credential
   for the same groups (with fresh keys, after your confirmation and passphrase) and then revokes the old one. These are
   two calls, not one transaction: the new secret is shown first, and if revoking the old credential fails the page says
   so and you revoke it from the list. Until the old one is revoked, scripts that use it keep working.

Choosing the reproductive, symptoms or routes group needs an extra confirmation each (one tick box per group on the form,
and again when you replace such a credential). Symptoms are the 39 symptom categories; routes are workout routes (GPS
locations), which a phone sends only when its owner turned that on in Settings, and which can never be written. A key
made before these groups existed does not open them: groups added later get their keys through a key rotation.

The page offers read access only. The credential opens the data groups you chose and nothing else: the choice is
enforced by keys, not only by a setting.

The list shows each credential's name, groups, creation and expiry, and when it was last used, never its secret.
**Revoke** stops it at once. If the secret may have leaked, choose "the secret leaked": the groups it could read also get
new keys, so data stored afterwards stays out of its reach (data it could already read stays readable to whoever holds
the secret). That needs your passphrase typed within the last 10 minutes.

A full key replacement or recovery of the account stops every credential: their key material is dropped, a notice names
each, and the list shows them as stopped with **Create a replacement**. Make the replacements, then give the scripts
the new secrets. Creation,
revocation and the first use from a new network raise a notice under Overview.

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
| `/api/v1/types` | The readable types that have samples, with their earliest start and latest end |
| `/api/v1/sync-status` | Per readable group: the latest sample end and when it was uploaded |
| `/api/v1/samples?type=&fromUs=&toUs=&limit=&cursor=` | Samples of one type overlapping `[fromUs, toUs)`, by start time |
| `/api/v1/samples/{uuid}` | One sample |
| `/api/v1/changes?limit=&cursor=` | Stores and deletes since the cursor, oldest first |

Payloads are decrypted on the server with the credential's own keys. A sample whose payload cannot be read has a
`payloadStatus` of `Unreadable` or `TooLarge` instead of a payload; the page still comes back.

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

curl, with the credential in an environment variable that a secret manager or your shell profile fills (not typed on the
command line, where it ends up in the shell history):

```sh
curl -sS -H "Authorization: Bearer $VITALSTREAM_TOKEN" "https://your-server/api/v1/types"
```

Python, reading all samples of one type with the standard library only:

```python
import json
import os
import urllib.parse
import urllib.request

BASE = "https://your-server/api/v1"
TOKEN = os.environ["VITALSTREAM_TOKEN"]  # from your secret manager


def get(path, **query):
    query = {k: v for k, v in query.items() if v is not None}
    url = f"{BASE}/{path}" + ("?" + urllib.parse.urlencode(query) if query else "")
    request = urllib.request.Request(url, headers={"Authorization": f"Bearer {TOKEN}"})
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.load(response)


def samples(sample_type, from_us, to_us):
    cursor = None
    while True:
        page = get("samples", type=sample_type, fromUs=from_us, toUs=to_us, limit=500, cursor=cursor)
        yield from page["samples"]
        cursor = page.get("nextCursor")
        if not cursor:
            return


print(get("me")["readableGroups"])
```

On a 429, wait and try again (a retry loop with a growing delay); on a 401 stop and check the credential on the API
access page.

## Safety

* Keep the secret in a secret manager or an environment variable, never in a script, a repository, a chat or a ticket.
  Do not print it in logs or CI output.
* Give each script its own credential with the fewest groups it needs. Names tell you in the list which one a notice is
  about.
* Prefer a short expiry and replace the credential before it ends. A credential that is no longer used should be revoked, not left to expire.
* If the secret may have leaked, revoke it as leaked at once. Rotate whatever stored it.
* The API is read-only here. Writing samples to your phone needs a credential with a write scope, which this page does not
  make.
* Do not send it to a third party or paste it into a tool you do not run yourself: whoever holds it can read the chosen
  groups until you revoke it.
