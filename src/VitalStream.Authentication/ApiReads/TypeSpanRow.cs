// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.ApiReads;

/// <summary>One row of <see cref="SampleCatalog"/>'s query. Never prints its values.</summary>
internal sealed class TypeSpanRow
{
    public required string Type { get; init; }

    public long EarliestStartUs { get; init; }

    public long LatestEndUs { get; init; }

    public long LatestStartUs { get; init; }

    public DateTimeOffset LatestUploadedAt { get; init; }

    public override string ToString() => nameof(TypeSpanRow);
}
