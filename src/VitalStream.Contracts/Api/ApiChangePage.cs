// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>Sealed changes in order; keep the cursor to ask later what changed since.</summary>
public sealed record ApiChangePage(SealedKeys Keys, IReadOnlyList<SealedRecord> Records, string NextCursor, bool HasMore)
{
    public override string ToString() => nameof(ApiChangePage);
}
