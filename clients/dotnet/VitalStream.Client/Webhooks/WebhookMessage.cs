// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Records;

namespace VitalStream.Client.Webhooks;

/// <summary>The body of a webhook request, before opening. Fields not listed here are ignored.</summary>
public sealed record WebhookMessage(
    int Version,
    string Event,
    Guid WebhookId,
    Guid DeliveryId,
    SealedKeys? Keys = null,
    IReadOnlyList<SealedRecord?>? Records = null);
