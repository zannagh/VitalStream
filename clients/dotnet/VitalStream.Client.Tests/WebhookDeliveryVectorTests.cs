// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text;
using System.Text.Json;
using VitalStream.Client.Records;
using VitalStream.Client.Webhooks;

namespace VitalStream.Client.Tests;

public sealed class WebhookDeliveryVectorTests
{
    private static readonly JsonElement Vector = Vectors.Load("vs1/webhook-delivery.json");

    private readonly FixedTime time = new(DateTimeOffset.FromUnixTimeSeconds(long.Parse(Vector.Text("timestamp"), CultureInfo.InvariantCulture)));

    [Fact]
    public void TheDelivery_Verifies_AndOpensToTheVectorsPayloads()
    {
        var received = Receiver().Receive(Headers(), Body());

        Assert.False(received.IsRepeat);
        Assert.Equal(WebhookEvents.Records, received.Message.Event);
        Assert.Equal(
            Vector.GetProperty("payloads").EnumerateArray().Select(p => p.GetString()),
            received.Records.Where(r => r.Status == RecordStatus.Opened).Select(r => Encoding.UTF8.GetString(r.Payload!)));
        Assert.Equal(RecordStatus.Deleted, received.Records[^1].Status);
    }

    [Fact]
    public void AChangedBody_IsRefused()
    {
        var body = Body();
        body[^2] ^= 1;

        var refused = Assert.Throws<WebhookRejectedException>(() => Receiver().Receive(Headers(), body));
        Assert.Equal(WebhookRejection.WrongSignature, refused.Reason);
    }

    [Theory]
    [InlineData(-301, true)]
    [InlineData(-300, false)]
    [InlineData(300, false)]
    [InlineData(301, true)]
    public void TheTimestamp_MayBeFiveMinutesOff(int offsetSeconds, bool refused)
    {
        time.Now = time.Now.AddSeconds(offsetSeconds);

        var thrown = Record.Exception(() => Receiver().Receive(Headers(), Body()));

        Assert.Equal(refused, thrown is WebhookRejectedException { Reason: WebhookRejection.Stale });
        Assert.Equal(refused, thrown is not null);
    }

    [Theory]
    [InlineData(WebhookHeaders.Signature)]
    [InlineData(WebhookHeaders.Timestamp)]
    [InlineData(WebhookHeaders.Delivery)]
    public void AMissingHeader_IsRefused(string missing)
    {
        var headers = Headers();

        var refused = Assert.Throws<WebhookRejectedException>(() => Receiver().Receive(name => name == missing ? null : headers(name), Body()));
        Assert.Equal(WebhookRejection.Malformed, refused.Reason);
    }

    [Fact]
    public void AnotherSecret_IsRefused()
    {
        var other = WebhookSecret.Parse("vsw_" + new string('0', 32) + "_" + new string('A', 43));
        var receiver = new WebhookReceiver(other, ReceiverKey.Parse(Vector.Text("privateKey")), time: time);

        Assert.Throws<WebhookRejectedException>(() => receiver.Receive(Headers(), Body()));
    }

    [Fact]
    public void AFinishedMessage_ComesBackAsARepeat_ForTenMinutes()
    {
        var seen = new MemorySeenDeliveries(time);
        var receiver = Receiver(seen);
        receiver.Complete(receiver.Receive(Headers(), Body()));

        var repeat = receiver.Receive(Headers(), Body());
        time.Now = time.Now.AddMinutes(10);
        seen.Add(Guid.NewGuid(), time.Now);

        Assert.True(repeat.IsRepeat);
        Assert.Empty(repeat.Records);
        Assert.False(seen.Contains(Guid.Parse(Vector.Text("deliveryId"))));
    }

    [Fact]
    public void ReplayProtection_IsOnWithoutAStore()
    {
        var receiver = Receiver();
        receiver.Complete(receiver.Receive(Headers(), Body()));

        Assert.True(receiver.Receive(Headers(), Body()).IsRepeat);
    }

    [Fact]
    public void ARecordsOfAnotherAccount_AreRefused()
    {
        var receiver = new WebhookReceiver(WebhookSecret.Parse(Vector.Text("secret")), ReceiverKey.Parse(Vector.Text("privateKey")), userId: Guid.NewGuid(), time: time);

        var received = receiver.Receive(Headers(), Body());

        Assert.Equal([RecordStatus.Refused, RecordStatus.Refused, RecordStatus.Refused, RecordStatus.Deleted], received.Records.Select(r => r.Status));
    }

    private WebhookReceiver Receiver(ISeenDeliveries? seen = null) =>
        new(WebhookSecret.Parse(Vector.Text("secret")), ReceiverKey.Parse(Vector.Text("privateKey")), seen, time: time);

    private static Func<string, string?> Headers() => name => name switch
    {
        WebhookHeaders.Delivery => Vector.Text("deliveryId"),
        WebhookHeaders.Timestamp => Vector.Text("timestamp"),
        WebhookHeaders.Signature => Vector.Text("signature"),
        _ => null,
    };

    private static byte[] Body() => Encoding.UTF8.GetBytes(Vector.Text("body"));
}
