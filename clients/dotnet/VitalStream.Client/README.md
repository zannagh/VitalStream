# VitalStream.Client

Client for the VitalStream API and webhooks. Records arrive sealed (suite VS1); this package opens them with your own
private key, which never leaves your machine.

## Install

The package is on GitHub Packages, which needs a token even for reading: a GitHub personal access token (classic) with
the `read:packages` scope. Keep it in an environment variable, not in a file you commit.

```sh
dotnet nuget add source https://nuget.pkg.github.com/zannagh/index.json \
  --name vitalstream --username YOUR_GITHUB_USER --password "$GITHUB_PACKAGES_TOKEN" --store-password-in-clear-text
dotnet add package VitalStream.Client --version 0.1.0
```

`--store-password-in-clear-text` is needed on macOS and Linux, where NuGet cannot encrypt the password; the token ends
up in your user-level `NuGet.Config`, so use a token that can only read packages.

## Reading with an API credential

```csharp
var client = new VitalStreamClient(
    http, // one HttpClient per process
    new Uri("https://your-server"),
    ApiCredential.Parse(Environment.GetEnvironmentVariable("VITALSTREAM_TOKEN")!),
    ReceiverKey.Parse(File.ReadAllText("vitalstream.key")));

await foreach (var record in client.SamplesAsync("HKQuantityTypeIdentifierStepCount"))
{
    // record.Status: Opened (record.Payload is JSON), Deleted, Unavailable or Refused
}

// The change feed: keep the cursor of each page you handled, and start over on ChangeCursorExpiredException.
await foreach (var page in client.ChangesAsync(savedCursor))
{
    Handle(page.Records);
    savedCursor = page.NextCursor;
}
```

`GetMeAsync`, `GetTypesAsync`, `GetSyncStatusAsync`, `GetSampleAsync`, and with a write scope `WriteAsync`,
`GetWriteAsync` and `DeleteSampleAsync`. A 429 is retried with a growing delay (`VitalStreamClientOptions`); a 401 never
is. Errors are `VitalStreamApiException` with the status, and name the path, never the credential. The server address
must use https (plain http only for a loopback address) and hold no query, fragment, user name or password. An answer
that arrived through a redirect is refused (status 0), as is a network failure (the `HttpRequestException` inside); a
cancellation stays an `OperationCanceledException`.

## Managing webhooks with a management key

```csharp
var manager = new WebhookManagementClient(
    http, new Uri("https://your-server"),
    ManagementKey.Parse(Environment.GetEnvironmentVariable("VITALSTREAM_MANAGEMENT_KEY")!),
    ReceiverKey.Parse(File.ReadAllText("agent.key")));

var created = await manager.CreateAsync(new WebhookSpec("Home server", "https://hooks.example.com/in", receiverPublicKey, ["activity"]));
// created.Secret.Reveal() is the signing secret, shown once: move it into the receiver's secret store.
```

The account's phone holds the group keys: the webhook is made without any and sends nothing until the owner approves it
on the phone, after comparing the receiver key's eight words.

## Webhooks

```csharp
// One receiver per process: it remembers finished message ids (in memory unless you pass a shared ISeenDeliveries).
var receiver = new WebhookReceiver(
    WebhookSecret.Parse(Environment.GetEnvironmentVariable("VITALSTREAM_WEBHOOK_SECRET")!),
    ReceiverKey.Parse(File.ReadAllText("receiver.key")));

// In your endpoint, with the body bytes exactly as received:
var received = receiver.Receive(name => request.Headers[name], body); // throws WebhookRejectedException
if (!received.IsRepeat)
{
    foreach (var record in received.Records)
    {
        // record.Status: Opened (record.Payload is JSON), Deleted, Unavailable or Refused
    }

    receiver.Complete(received); // after the work: a repeat of this message then comes back with IsRepeat
}
```

Records come only with keys locked to this webhook's credential; the account is the one of the first message whose
group key opens, unless you pass `userId`. That pin lives in the instance (`WebhookReceiver`, `VitalStreamClient`,
`SealedRecordOpener`): keep one per process, or pass `userId` so a restart cannot pin another account. A record that does not verify, is malformed or comes with other keys is `Refused`, and the others
still open.

`ReceiverKey.Generate()` makes a key pair: paste `PublicKey` into VitalStream and keep `ExportPrivateKey()` in a file
only you can read. Neither a key nor a secret appears in `ToString()` or in an exception message.

`Words` gives the public key's eight words. Once your account's keys move to your phone, the phone asks you to approve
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

- **Breaking:** `WebhookManagementClient.RotateAsync` is gone: the server answers a new secret with `409 phone_keys`.
  Delete the webhook and make a new one.
- **Breaking:** `CreateAsync` no longer seals group keys for the receiver. It throws `InvalidOperationException` before
  anything is made when `GET /webhooks/keys` does not answer `awaitsPhone`. The agent's key is no longer used.

### 0.2.0

- `ReceiverKey.Words`: the public key's eight words, which the phone shows before approving the key (vector
  `vs1/receiver-words.json`).
- **Breaking:** `TypeSpan` gains `LatestStartUs`, the start of the type's newest sample, as a fifth positional
  parameter, because `GET /api/v1/types` now answers it. Code that reads `TypeSpan` is unaffected; code that constructs
  one itself (in tests, for example) must pass the new value.
- **Breaking:** `WhoAmI` gains `UserId`, the account's id, as a sixth positional parameter, because `GET /api/v1/me`
  now answers it (a signed write covers it). The same applies: only code that constructs a `WhoAmI` must change.
- Signed writes for accounts whose phone holds the keys: `ClientSigningKey` (`Generate`, `Parse`, `ExportSeed`; its
  `PublicKey` goes into the web form, its `Words` under the role `api-signer` are compared on the phone). With
  `VitalStreamClientOptions.SigningKey` set, `WriteAsync` sends `signedAtMs` and `signature`, and `DeleteSampleAsync`
  sends `VitalStream-Signed-At` and `VitalStream-Signature`. A value that is not finite is refused before anything is
  sent. Vector: `vs1/client-write.json`.
- `AwaitsPhone` on `CreatedWebhook` and `ManagementKeys`: true when the account's phone holds the keys. The management
  client then makes a webhook without wraps, and the webhook sends nothing until the phone approves it.
- `WebhookView` gains `PausedAt` and `PausedFor` (`move`, `key-change`, `ended-by-phone` or `new`): why a webhook waits
  for the phone.

### 0.1.0

- First release.
