// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>
/// Changes in the order they were made. Keep <c>nextCursor</c> and pass it back later to get what changed
/// since; <c>hasMore</c> says whether more are waiting now.
/// </summary>
public sealed record ApiChangePage(IReadOnlyList<ApiChange> Changes, string NextCursor, bool HasMore)
{
    public override string ToString() => nameof(ApiChangePage);
}
