// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>A page of sealed records of one type, by start time.</summary>
public sealed record ApiSamplePage(SealedKeys Keys, IReadOnlyList<SealedRecord> Records, string? NextCursor)
{
    public override string ToString() => nameof(ApiSamplePage);
}
