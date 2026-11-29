// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>
/// A queued write as its creator sees it. <c>verified</c> is true once the written sample came back from the phone in
/// an upload; <c>sampleUuid</c> is then the sample's UUID (readable through <c>samples/{uuid}</c> with a read scope).
/// </summary>
public sealed record ApiWrite(
    Guid Id,
    string Operation,
    string Type,
    string Tier,
    ApiWriteStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? AppliedAt,
    bool Verified,
    Guid? SampleUuid)
{
    public override string ToString() => nameof(ApiWrite);
}
