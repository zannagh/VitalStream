// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using VitalStream.Web.Series;
using VitalStream.Web.Tests.Ui;

namespace VitalStream.Web.Tests.Series;

/// <summary>
/// The shared <c>test/vectors/series-buckets.json</c>: <see cref="SeriesBucketing"/> is the reference, and the browser
/// reader's Worker (web/reader/src/series.ts) must sum up the same points into the same buckets, to the bit.
/// </summary>
public sealed class SeriesBucketVectorTests
{
    private static readonly JsonElement Vector = Load();

    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (var entry in Vector.GetProperty("cases").EnumerateArray())
        {
            data.Add(entry.GetProperty("name").GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Case_GivesThePublishedWidthAndBuckets(string name)
    {
        var entry = Vector.GetProperty("cases").EnumerateArray().Single(e => e.GetProperty("name").GetString() == name);
        var floor = Long(entry.GetProperty("floorUs"));
        var points = entry.GetProperty("points").EnumerateArray()
            .Select(p => new SeriesPoint(Long(p[0]), Long(p[0]), p[1].GetDouble())).ToList();

        if (entry.GetProperty("width").ValueKind == JsonValueKind.Null)
        {
            // No points: the server never asks for a width then, and any width gives no bucket.
            Assert.Empty(points);
            Assert.Empty(SeriesBucketing.Of(points, 1, floor));
            Assert.Empty(entry.GetProperty("buckets").EnumerateArray());
            return;
        }

        var width = SeriesBucketing.Width(points, floor);
        var buckets = SeriesBucketing.Of(points, width, floor);

        Assert.Equal(Long(entry.GetProperty("width")), width);
        var expected = entry.GetProperty("buckets").EnumerateArray()
            .Select(b => new SeriesBucket(Long(b[0]), b[1].GetInt32(), b[2].GetDouble(), b[3].GetDouble(), b[4].GetDouble())).ToList();
        Assert.Equal(expected, buckets);
    }

    private static long Long(JsonElement text) => long.Parse(text.GetString()!, CultureInfo.InvariantCulture);

    private static JsonElement Load()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root(), "test", "vectors", "series-buckets.json")));
        return document.RootElement.Clone();
    }
}
