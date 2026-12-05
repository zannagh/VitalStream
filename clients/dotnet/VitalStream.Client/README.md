# VitalStream.Client

Client for the VitalStream API and webhooks. Records arrive sealed (suite VS1); this package opens them with your own
private key, which never leaves your machine.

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

Records come only with keys locked to this webhook's credential; the account is the one of the first message unless
you pass `userId`. A record that does not verify, is malformed or comes with other keys is `Refused`, and the others
still open.

`ReceiverKey.Generate()` makes a key pair: paste `PublicKey` into VitalStream and keep `ExportPrivateKey()` in a file
only you can read. Neither a key nor a secret appears in `ToString()` or in an exception message.

## What the seal does and does not prove

VS1 keeps the content **confidential**: the server never holds a key that opens it. It does **not** prove to you that
a record is authentic against the server: the server can hold back records, send old ones again, or pass on records
that anyone holding the group's key sealed, such as another receiver or an agent with that group. The signature of a
webhook proves only that VitalStream sent the message.

See `docs/webhooks.md` and `docs/api.md` in the repository for the formats.
