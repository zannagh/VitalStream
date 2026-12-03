// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Series;

namespace VitalStream.Web.Tests.Series;

/// <summary>Buckets and the slots of series reads, without a database.</summary>
public sealed class SeriesBucketingTests
{
    [Fact]
    public void Buckets_HoldMinimumMaximumAndMean_AndEmptyStretchesHaveNone()
    {
        SeriesPoint[] points = [Point(0, 1), Point(1, 5), Point(2, 3), Point(100, 7)];

        var buckets = SeriesBucketing.Of(points, 10);

        Assert.Equal([new SeriesBucket(0, 3, 1, 5, 3), new SeriesBucket(100, 1, 7, 7, 7)], buckets);
    }

    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(0L, 599L)]
    [InlineData(0L, 600L)]
    [InlineData(long.MinValue, long.MaxValue)]
    public void TheWidth_SpreadsAnyRangeOverAtMostTheBuckets(long first, long last)
    {
        SeriesPoint[] points = [Point(first, -double.MaxValue), Point(last, double.MaxValue)];

        var buckets = SeriesBucketing.Of(points, SeriesBucketing.Width(points));

        Assert.Equal(2, buckets.Sum(b => b.Count));
        Assert.InRange(buckets.Count, 1, 2);
        Assert.All(buckets, b => Assert.True(double.IsFinite(b.Mean) && b.StartUs >= first && b.StartUs <= last));
    }

    [Fact]
    public void TheGate_GivesBackWhatItGranted()
    {
        var gate = new SeriesGate();
        var user = Guid.NewGuid();

        Assert.Equal(SeriesStart.Granted, gate.TryEnter(user));
        Assert.Equal(SeriesStart.Granted, gate.TryEnter(user));
        Assert.Equal(SeriesStart.AccountBusy, gate.TryEnter(user));
        Assert.Equal(SeriesStart.Granted, gate.TryEnter(Guid.NewGuid()));
        Assert.Equal(SeriesStart.ServerBusy, gate.TryEnter(Guid.NewGuid()));
        gate.Leave(user);
        Assert.Equal(SeriesStart.Granted, gate.TryEnter(user));
    }

    private static SeriesPoint Point(long at, double value) => new(at, at, value);
}
