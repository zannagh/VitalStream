# Privacy

What a VitalStream server stores and sees about an account whose keys are on the iPhone (every account set up since
setup moved to the phone). The consent text asked for at setup (`ConsentText`, shown on `/setup` and `/consent`) says the
same in short. This page is about the software; how a server is hosted, backed up and logged around it is up to whoever
runs it.

## Who is responsible

The operator of each server: whoever runs it, and that may be someone other than the authors of VitalStream. The
operator is the controller for the health data on their server. They name themselves in the consent text:

| Setting | Shown as |
| --- | --- |
| `VitalStream:Consent:OperatorName` | "Who is responsible: *name*, the operator of this server." Without it: "the operator of this server" |
| `VitalStream:Consent:OperatorContact` | Where questions and data protection requests go, such as an e-mail address |
| `VitalStream:Consent:PrivacyPolicyUrl` | A link to the operator's own privacy policy, under the text (https only) |

These fill in the text and need no new consent. A change to the wording itself does (see Versions).

## What the server cannot see

The iPhone seals every record before uploading it, using keys it controls. The server stores public keys
and locked copies of private keys it cannot open ([phone keys](phone-keys.md#setup-a-new-account-gets-phone-keys-from-the-start)).
It cannot read the values in records from the iPhone. Only the iPhone and readers the owner approves from it
(a browser reader, an API key, a webhook) can open the records ([web reading](web-reading.md)).

A browser reader decrypts in the browser, but the page that does it is served by this server. An operator who changes
that page can read what an open reader reads.

## What the server can see

- For each record: its ID, data group, type (such as heart rate), start and end time, size, salted identifier for its
  source, when it was uploaded and which of the account's phones uploaded it. These are stored in plaintext
  ([Database](hosting.md#database)).
- When a program you gave write access sends a value through the API, the server can read it as it arrives.
  The server checks it and encrypts it for the paired iPhone before storing it in the write queue.
- For API writes and deletes, the server stores the operation, data type, sample start and end times for a write,
  record ID for a delete, which API credential the program used, and the request status in plaintext.
- How many records the account stores and how many bytes they take.
- The account's name, passkeys (public keys), phones (model and iOS version), API keys (by name and scope), webhooks
  (by address), and the security notices about the account.
- For each API key, the networks it was used from, cut to /24 (IPv4) or /48 (IPv6), not full addresses.
- With Sign in with Apple linked: the Apple ID's identifier and the e-mail address Apple shares.
- With push hints on: each phone's push token.

## Location

Location and device events are off unless the owner turns them on. They are sealed and padded to one size. The
server sees their kind and their time rounded down to the minute ([context data](context-data.md#security)).
Workout routes uploaded from Health are sealed like other health records. The server sees their start and end times.
If the operator sets a map tile source, the viewer's browser loads tiles from that host when asked to, and that host learns
roughly which areas are viewed ([the map](context-data.md#the-map)).

## Logs

The server's own logs and traces keep only listed fields (`Logging/AllowedLogFields.cs`,
`Telemetry/SpanAllowListProcessor.cs`): no IP addresses, no health data. The request log has the method, route
template, status and duration. Client addresses are used in memory for rate limits. A reverse proxy or network in front
of the server may log IP addresses; that is the operator's setup.

## Keeping and deleting

- Records stay until they are deleted. A deleted record's ciphertext is dropped within about 7 days and its tombstone
  after 30 days.
- The owner can delete the account on `/security/delete`. It is deleted 7 days later and can be cancelled until then
  ([Account deletion](accounts.md#account-deletion)). Deleting the account is how consent is withdrawn.
- An iPhone keeps the keys and sign-in details of a recovery that was set aside until the owner deletes them in the app or
  deletes the app; moving the account to a new iPhone can delete them too. They are sealed to that iPhone and left out of
  backups ([setting a recovery aside](phone-keys.md#recovery-the-recovery-device-and-the-freeze)).
- An account whose setup is not finished within 7 days is deleted, with everything it holds.
- Backups are the operator's. A copy of the database keeps deleted data for as long as the copy is kept; the records in
  it stay sealed ([restore](restore.md)).

## Export

There is no export for an account whose keys are on the phone yet. The health records also stay in Apple Health on the
iPhone.

## Not a medical device

VitalStream is not a medical device. It is not meant to diagnose, treat or monitor a condition, or for emergencies.

## Versions

The account stores the version of the consent text it agreed to and when (`users.consent_version`,
`users.consented_at`). When the wording changes, the version changes:

- An account still in setup is asked again on `/setup` before it gets a setup QR.
- A ready account sees a note on the overview linking to `/consent`, where it reads the text and agrees. Nothing waits
  for that: sign-in, sync and the rest go on.
