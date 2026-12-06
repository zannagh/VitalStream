// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Api;

/// <summary>A write or delete waiting for, or done by, the owner's phone.</summary>
/// <remarks><see cref="Status"/> is <c>Pending</c>, <c>Leased</c>, <c>Applied</c>, <c>Rejected</c> or <c>Expired</c>.</remarks>
public sealed record SampleWrite(
    Guid Id,
    string Operation,
    string Type,
    string Tier,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? AppliedAt,
    bool Verified,
    Guid? SampleUuid);
