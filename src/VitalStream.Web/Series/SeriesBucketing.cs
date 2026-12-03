// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Series;

/// <summary>Sums up many points as minimum, maximum and mean per stretch of time. Empty stretches have no bucket.</summary>
public static class SeriesBucketing
{
    /// <summary>The most points a series carries one by one.</summary>
    public const int MaxRawPoints = 3000;

    public const int Buckets = 600;

    /// <summary>
    /// The width that spreads <paramref name="points"/> (not empty, oldest first) over at most <see cref="Buckets"/>
    /// buckets. A point that starts before <paramref name="floorUs"/>, the range's start, counts as at it.
    /// </summary>
    public static long Width(IReadOnlyList<SeriesPoint> points, long floorUs = long.MinValue)
    {
        ArgumentNullException.ThrowIfNull(points);
        var span = (Int128)Math.Max(points[^1].StartUs, floorUs) - Math.Max(points[0].StartUs, floorUs) + 1;
        return (long)((span + Buckets - 1) / Buckets);
    }

    /// <summary>The buckets of <paramref name="points"/>; each point is in exactly one.</summary>
    public static IReadOnlyList<SeriesBucket> Of(IReadOnlyList<SeriesPoint> points, long width, long floorUs = long.MinValue)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        var buckets = new List<SeriesBucket>();
        foreach (var point in points)
        {
            var first = Math.Max(points[0].StartUs, floorUs);
            var offset = (Int128)Math.Max(point.StartUs, floorUs) - first;
            Add(buckets, (long)(first + (offset / width * width)), point.Value);
        }

        return buckets;
    }

    private static void Add(List<SeriesBucket> buckets, long start, double value)
    {
        if (buckets.Count == 0 || buckets[^1].StartUs != start)
        {
            buckets.Add(new SeriesBucket(start, 1, value, value, value));
            return;
        }

        var bucket = buckets[^1];
        var count = bucket.Count + 1;

        // Weighted this way the mean of finite numbers stays finite, however far apart they are.
        var mean = (bucket.Mean * ((double)bucket.Count / count)) + (value / count);
        buckets[^1] = new SeriesBucket(start, count, Math.Min(bucket.Min, value), Math.Max(bucket.Max, value), mean);
    }
}
