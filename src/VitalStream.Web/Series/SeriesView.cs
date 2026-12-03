// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Series;

/// <summary>
/// The answer of a series read: either every number as a point (<see cref="Mode"/> <see cref="Raw"/>) or, above
/// <see cref="SeriesBucketing.MaxRawPoints"/> of them, buckets of <see cref="BucketUs"/> (<see cref="Buckets"/>), both
/// oldest first. <see cref="Limit"/> names the limit that ended the read early (rows, bytes or time): samples older than
/// <see cref="CoveredFromUs"/>, and possibly some at it, are then missing; when that equals <see cref="FromUs"/>, only
/// samples that started before the range are. <see cref="StartedBefore"/> counts the numbers of samples that started
/// before the range and run into it; they are in the series, in buckets as at its start. Never prints its values.
/// </summary>
public sealed record SeriesView(
    string Mode,
    long? FromUs,
    long? BeforeUs,
    string Unit,
    bool Category,
    int Rows,
    IReadOnlyList<SeriesPoint> Points,
    IReadOnlyList<SeriesBucket> Buckets,
    long BucketUs,
    SeriesOmitted Omitted,
    string? Limit,
    long? CoveredFromUs,
    int StartedBefore)
{
    public const string Raw = "raw";

    public const string Bucketed = "buckets";

    public override string ToString() => nameof(SeriesView);
}
