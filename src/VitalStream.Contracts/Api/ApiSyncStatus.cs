// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>Every group the credential can read, sorted by name.</summary>
public sealed record ApiSyncStatus(IReadOnlyList<ApiGroupStatus> Groups)
{
    public override string ToString() => nameof(ApiSyncStatus);
}
