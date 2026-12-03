// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Series;

/// <summary>Sums up many points as minimum, maximum and mean per stretch of time. Empty stretches have no bucket.</summary>
public static class SeriesBucketing
{
    /// <summary>The most points a series carries one by one.</summary>
    public const int MaxRawPoints = 3000;

    public const int Buckets = 600;

    /// <summary>The width that spreads <paramref name="points"/> (not empty, oldest first) over at most <see cref="Buckets"/> buckets.</summary>
    public static long Width(IReadOnlyList<SeriesPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        var span = (Int128)points[^1].StartUs - points[0].StartUs + 1;
        return (long)((span + Buckets - 1) / Buckets);
    }

    public static IReadOnlyList<SeriesBucket> Of(IReadOnlyList<SeriesPoint> points, long width)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        var buckets = new List<SeriesBucket>();
        foreach (var point in points)
        {
            var offset = (Int128)point.StartUs - points[0].StartUs;
            var start = (long)(points[0].StartUs + (offset / width * width));
            if (buckets.Count == 0 || buckets[^1].StartUs != start)
            {
                buckets.Add(new SeriesBucket(start, 1, point.Value, point.Value, point.Value));
                continue;
            }

            var bucket = buckets[^1];
            var count = bucket.Count + 1;

            // Weighted this way the mean of finite numbers stays finite, however far apart they are.
            var mean = (bucket.Mean * ((double)bucket.Count / count)) + (point.Value / count);
            buckets[^1] = new SeriesBucket(start, count, Math.Min(bucket.Min, point.Value), Math.Max(bucket.Max, point.Value), mean);
        }

        return buckets;
    }
}
