// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Management;

/// <summary>A webhook as the management API lists it. <c>PublicKey</c> is the receiver's raw public key.</summary>
public sealed record WebhookView(
    Guid Id,
    string Name,
    string Url,
    byte[]? PublicKey,
    IReadOnlyList<string> Groups,
    string? CreatedByKey,
    string State,
    int ConsecutiveFailures,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSuccessAt,
    DateTimeOffset? ExpiresAt,
    IReadOnlyList<string>? LocationEvents = null,
    int? CollectMinutes = null,
    string? WaitingFor = null,
    DateTimeOffset? PausedAt = null,
    string? PausedFor = null);
