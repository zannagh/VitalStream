// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Series;

/// <summary>The numbers of the samples that start in one stretch of time, from <see cref="StartUs"/> on. Never prints its values.</summary>
public sealed record SeriesBucket(long StartUs, int Count, double Min, double Max, double Mean)
{
    public override string ToString() => nameof(SeriesBucket);
}
