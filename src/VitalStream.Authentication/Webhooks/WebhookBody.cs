// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using System.Text.Json.Serialization;
using VitalStream.Authentication.ApiReads;
using VitalStream.Contracts.Api;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>A delivery's JSON body; records come as a <see cref="SealedEnvelope"/>. The format is described in <c>docs/webhooks.md</c>.</summary>
internal sealed record WebhookBody(int Version, string Event, Guid WebhookId, Guid DeliveryId, SealedKeys? Keys, IReadOnlyList<SealedRecord>? Records)
{
    private const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>The body of a delivery; a ping or resync has no envelope.</summary>
    public static byte[] Of(Webhook webhook, WebhookDelivery delivery, SealedEnvelope? envelope) => JsonSerializer.SerializeToUtf8Bytes(
        new WebhookBody(CurrentVersion, NameOf(delivery.Event), webhook.Id, delivery.Id, envelope?.Keys, envelope?.Records), Json);

    public static string NameOf(WebhookEvent value) => value.ToString().ToLowerInvariant();

    public override string ToString() => nameof(WebhookBody);
}
