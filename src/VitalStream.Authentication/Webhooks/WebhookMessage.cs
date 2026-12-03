// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

/// <summary>One signed attempt, ready to send.</summary>
public sealed record WebhookMessage(string Url, Guid DeliveryId, string Event, string Timestamp, string Signature, byte[] Body)
{
    public override string ToString() => nameof(WebhookMessage);
}
