// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>The sample types the credential can read that have samples, sorted by name.</summary>
public sealed record ApiTypeList(IReadOnlyList<ApiTypeSpan> Types)
{
    public override string ToString() => nameof(ApiTypeList);
}
