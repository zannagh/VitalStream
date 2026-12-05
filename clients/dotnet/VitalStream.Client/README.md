# VitalStream.Client

Client for the VitalStream API and webhooks. Records arrive sealed (suite VS1); this package opens them with your own
private key, which never leaves your machine.

## Webhooks

```csharp
var receiver = new WebhookReceiver(
    WebhookSecret.Parse(Environment.GetEnvironmentVariable("VITALSTREAM_WEBHOOK_SECRET")!),
    ReceiverKey.Parse(File.ReadAllText("receiver.key")),
    new MemorySeenDeliveries());

// In your endpoint, with the body bytes exactly as received:
var received = receiver.Receive(name => request.Headers[name], body); // throws WebhookRejectedException
if (!received.IsRepeat)
{
    foreach (var record in received.Records)
    {
        // record.Status: Opened (record.Payload is JSON), Deleted, Unavailable or Refused
    }
}

receiver.Complete(received);
```

`ReceiverKey.Generate()` makes a key pair: paste `PublicKey` into VitalStream and keep `ExportPrivateKey()` in a file
only you can read. Neither a key nor a secret appears in `ToString()` or in an exception message.

See `docs/webhooks.md` and `docs/api.md` in the repository for the formats.
