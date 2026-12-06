// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using VitalStream.Authentication.Browsing;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Ui;

/// <summary>
/// The shared <c>test/vectors/context-lines.json</c>: the server's location page is the reference, and the browser's port
/// (wwwroot/js/sealed/context.js and zones.js) must show the same times, days and timeline rows.
/// </summary>
public sealed class ContextLinesVectorTests
{
    private static readonly JsonElement Fixture = Load();

    [Fact]
    public void Times_AreWrittenAsPublished()
    {
        foreach (var entry in Fixture.GetProperty("times").EnumerateArray())
        {
            var zone = DayZone.Of(entry.GetProperty("zone").GetString());
            Assert.Equal(entry.GetProperty("text").GetString(), zone.Text(Long(entry.GetProperty("us"))));
        }
    }

    [Fact]
    public void Days_HaveThePublishedRanges()
    {
        foreach (var entry in Fixture.GetProperty("days").EnumerateArray())
        {
            var zone = DayZone.Of(entry.GetProperty("zone").GetString());
            var day = entry.GetProperty("day").GetString();
            Assert.True(zone.TryRange(day, out var from, out var before), day);
            Assert.Equal((Long(entry.GetProperty("fromUs")), Long(entry.GetProperty("beforeUs"))), (from, before));
        }
    }

    public static TheoryData<string, string> Timelines()
    {
        var data = new TheoryData<string, string>();
        foreach (var entry in Fixture.GetProperty("timelines").EnumerateArray())
        {
            data.Add(entry.GetProperty("zone").GetString()!, entry.GetProperty("name").GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Timelines))]
    public void Timeline_HasThePublishedRows(string zoneName, string name)
    {
        var entry = Fixture.GetProperty("timelines").EnumerateArray()
            .Single(e => e.GetProperty("zone").GetString() == zoneName && e.GetProperty("name").GetString() == name);
        var events = entry.GetProperty("events").EnumerateArray()
            .Select(e => new DecryptedSample(Long(e.GetProperty("startUs")), 0, e.GetProperty("payload").GetString(), Shortened: false)).ToList();

        var rows = ContextTimelineRows.Of(events, DayZone.Of(zoneName))
            .Select(r => (r.Time, r.Title, r.Detail, r.Style, r.IsPlace)).ToList();

        var expected = entry.GetProperty("rows").EnumerateArray().Select(r => (
            r.GetProperty("time").GetString()!, r.GetProperty("title").GetString()!, Detail(r),
            r.GetProperty("style").GetString()!, r.GetProperty("isPlace").GetBoolean())).ToList();
        Assert.Equal(expected, rows);
    }

    // A detail cut inside a surrogate pair is written as UTF-16 units too, as the JSON reader cannot give it back as text.
    private static string Detail(JsonElement row) =>
        row.TryGetProperty("detailUnits", out var units)
            ? new string([.. units.EnumerateArray().Select(u => (char)u.GetInt32())])
            : row.GetProperty("detail").GetString()!;

    private static long Long(JsonElement text) => long.Parse(text.GetString()!, CultureInfo.InvariantCulture);

    private static JsonElement Load()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root(), "test", "vectors", "context-lines.json")));
        return document.RootElement.Clone();
    }
}
