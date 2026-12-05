// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VitalStream.Client.Json;
using VitalStream.Client.Records;

namespace VitalStream.Client.Webhooks;

/// <summary>
/// Checks a webhook request's signature and opens its records. The secret proves who sent it; the private key opens it.
/// </summary>
public sealed class WebhookReceiver
{
    /// <summary>How far a request's timestamp may be off.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    /// <summary>How long a finished message id is remembered.</summary>
    public static readonly TimeSpan RememberFor = TimeSpan.FromMinutes(10);

    private readonly WebhookSecret secret;
    private readonly SealedRecordOpener opener;
    private readonly ISeenDeliveries seen;
    private readonly TimeProvider clock;

    /// <summary>Initializes a new instance of the <see cref="WebhookReceiver"/> class.</summary>
    /// <param name="secret">The webhook's signing secret.</param>
    /// <param name="key">The receiver's private key.</param>
    /// <param name="seen">Where finished message ids are kept; in memory of this instance when null.</param>
    /// <param name="userId">The account the records must belong to; the first message's account is kept when null.</param>
    /// <param name="time">The clock; the system's when null.</param>
    public WebhookReceiver(WebhookSecret secret, ReceiverKey key, ISeenDeliveries? seen = null, Guid? userId = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(secret);
        ArgumentNullException.ThrowIfNull(key);
        this.secret = secret;
        clock = time ?? TimeProvider.System;
        opener = new SealedRecordOpener(key, secret.Id, userId);
        this.seen = seen ?? new MemorySeenDeliveries(clock);
    }

    /// <summary>Checks the signature and the age. Throws <see cref="WebhookRejectedException"/> unless both are right.</summary>
    /// <param name="deliveryId">The <see cref="WebhookHeaders.Delivery"/> header.</param>
    /// <param name="timestamp">The <see cref="WebhookHeaders.Timestamp"/> header.</param>
    /// <param name="signature">The <see cref="WebhookHeaders.Signature"/> header.</param>
    /// <param name="body">The body bytes exactly as received.</param>
    public void Verify(string? deliveryId, string? timestamp, string? signature, ReadOnlySpan<byte> body)
    {
        if (deliveryId is null || timestamp is null || signature is null
            || !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            throw new WebhookRejectedException(WebhookRejection.Malformed, "A signature header is missing or malformed.");
        }

        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, secret.SigningKey);
        hmac.AppendData(Encoding.UTF8.GetBytes($"{deliveryId}.{timestamp}."));
        hmac.AppendData(body);
        var expected = Encoding.ASCII.GetBytes("v1=" + Convert.ToHexStringLower(hmac.GetHashAndReset()));
        if (!CryptographicOperations.FixedTimeEquals(expected, Encoding.UTF8.GetBytes(signature)))
        {
            throw new WebhookRejectedException(WebhookRejection.WrongSignature, "The signature does not match.");
        }

        var age = clock.GetUtcNow().ToUnixTimeSeconds() - seconds;
        if (age > MaxAge.TotalSeconds || age < -MaxAge.TotalSeconds)
        {
            throw new WebhookRejectedException(WebhookRejection.Stale, "The timestamp is more than five minutes off.");
        }
    }

    /// <summary>Verifies the request, then reads and opens it. Call <see cref="Complete"/> once the work is done.</summary>
    /// <param name="header">Looks up a request header by name, for example <c>name =&gt; request.Headers[name]</c>.</param>
    /// <param name="body">The body bytes exactly as received.</param>
    public ReceivedWebhook Receive(Func<string, string?> header, byte[] body)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(body);
        var deliveryId = header(WebhookHeaders.Delivery);
        Verify(deliveryId, header(WebhookHeaders.Timestamp), header(WebhookHeaders.Signature), body);
        var message = Parse(body);
        if (!Guid.TryParse(deliveryId, out var headerId) || headerId != message.DeliveryId)
        {
            throw new WebhookRejectedException(WebhookRejection.Malformed, "The body names another message than the header.");
        }

        if (seen.Contains(message.DeliveryId))
        {
            return new ReceivedWebhook(message, [], IsRepeat: true);
        }

        var records = opener.Open(message.Keys, message.Records);
        return new ReceivedWebhook(message, records, IsRepeat: false);
    }

    /// <summary>Remembers a finished message for ten minutes, so a repeat is not worked on again. Call it after the work, not before.</summary>
    public void Complete(ReceivedWebhook received)
    {
        ArgumentNullException.ThrowIfNull(received);
        seen.Add(received.Message.DeliveryId, clock.GetUtcNow() + RememberFor);
    }

    private static WebhookMessage Parse(byte[] body)
    {
        try
        {
            return JsonSerializer.Deserialize(body, ClientJsonContext.Default.WebhookMessage)
                ?? throw new WebhookRejectedException(WebhookRejection.Malformed, "The body is not a webhook message.");
        }
        catch (JsonException exception)
        {
            throw new WebhookRejectedException(WebhookRejection.Malformed, "The body is not a webhook message.", exception);
        }
    }
}
