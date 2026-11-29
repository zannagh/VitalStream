// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>A page of samples; pass <c>nextCursor</c> back for the next one. Null when there is no more.</summary>
public sealed record ApiSamplePage(IReadOnlyList<ApiSample> Samples, string? NextCursor)
{
    public override string ToString() => nameof(ApiSamplePage);
}
