// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Webhooks;

/// <summary>One row of a webhook's delivery log. Failure is one fixed word; nothing the receiver sent is kept.</summary>
public sealed record WebhookDeliveryView(
    Guid Id,
    string Event,
    string Status,
    bool Manual,
    int Attempts,
    int? HttpStatus,
    string? Failure,
    int? DurationMs,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastAttemptAt);
