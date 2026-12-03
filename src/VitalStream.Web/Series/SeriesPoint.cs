// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Series;

/// <summary>One sample's number. Never prints its values.</summary>
public sealed record SeriesPoint(long StartUs, long EndUs, double Value)
{
    public override string ToString() => nameof(SeriesPoint);
}
