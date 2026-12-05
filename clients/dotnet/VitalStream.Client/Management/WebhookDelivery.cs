// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Management;

/// <summary>One entry of a webhook's delivery log (kept 7 days).</summary>
public sealed record WebhookDelivery(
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
