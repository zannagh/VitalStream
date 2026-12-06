// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VitalStream.Authentication.Browsing;
using VitalStream.Web.Maps;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Ui;

/// <summary>
/// The shared <c>test/vectors/context-routes.json</c>: the server's route reading and timeline are the reference, and the
/// browser's port (wwwroot/js/sealed/routes.js and workouts.js) must show the same routes, labels, paths and rows.
/// </summary>
public sealed class ContextRoutesVectorTests
{
    private static readonly JsonElement Fixture = Load();

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var entry in Fixture.GetProperty("cases").EnumerateArray())
        {
            data.Add(entry.GetProperty("name").GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Day_HasThePublishedRoutesAndRows(string name)
    {
        var entry = Fixture.GetProperty("cases").EnumerateArray().Single(e => e.GetProperty("name").GetString() == name);
        var zone = DayZone.Of(entry.GetProperty("zone").GetString());
        var routes = RoutesOf(entry);
        var events = Samples(entry.GetProperty("events")).ToList();
        var points = events.Select(ContextEventText.PointOf).OfType<LocationPoint>().ToList();

        Assert.Equal(entry.GetProperty("incomplete").GetBoolean(), routes.Incomplete);
        Assert.Equal(entry.GetProperty("routes").EnumerateArray().Select(Expected).ToList(), routes.Routes.Select(r => Actual(r, zone)).ToList());
        Assert.Equal(entry.GetProperty("hidden").EnumerateArray().Select(h => h.GetInt32()).ToArray(), routes.Hidden(points));
        var rows = WorkoutTimelineRows.Of(events, routes, points, zone).Select(r => (r.Time, r.Title, r.Detail, r.Style, r.IsPlace)).ToList();
        var expected = entry.GetProperty("rows").EnumerateArray().Select(r => (
            r.GetProperty("time").GetString()!, r.GetProperty("title").GetString()!, r.GetProperty("detail").GetString()!,
            r.GetProperty("style").GetString()!, r.GetProperty("isPlace").GetBoolean())).ToList();
        Assert.Equal(expected, rows);
    }

    // What DayRouteReader.ReadAsync makes of a listing that holds every record, each series read from it.
    private static DayRoutes RoutesOf(JsonElement entry)
    {
        var (fromUs, beforeUs) = (Long(Fixture.GetProperty("fromUs")), Long(Fixture.GetProperty("beforeUs")));
        var listed = Samples(entry.GetProperty("listed")).ToList();
        var (series, incomplete) = DayRouteReader.SeriesOf(listed, fromUs);
        var routes = new List<WorkoutRoute>();
        foreach (var (startUs, endUs) in series)
        {
            var (found, missing) = DayRouteReader.Assemble([.. listed.Where(s => s.StartUs == startUs && s.EndUs == endUs)]);
            routes.AddRange(found);
            incomplete |= missing;
        }

        if (routes.Count == 0)
        {
            return new DayRoutes([], incomplete) { FromUs = fromUs, BeforeUs = beforeUs };
        }

        var workouts = Samples(entry.GetProperty("workouts")).ToList();
        var (thinned, cutDown) = DayRouteReader.Thin(routes);
        return new DayRoutes([.. thinned.Select(r => DayRouteReader.WithWorkout(r, workouts))], incomplete || cutDown) { FromUs = fromUs, BeforeUs = beforeUs };
    }

    private static string Expected(JsonElement route) => string.Join(
        '|',
        route.GetProperty("startUs").GetString(),
        route.GetProperty("endUs").GetString(),
        route.GetProperty("points").GetInt32().ToString(CultureInfo.InvariantCulture),
        route.GetProperty("firstUs").GetString(),
        route.GetProperty("lastUs").GetString(),
        route.GetProperty("activity").ValueKind == JsonValueKind.Null ? "-" : route.GetProperty("activity").GetString(),
        route.GetProperty("workoutSpan") is { ValueKind: JsonValueKind.Array } span ? $"{span[0].GetString()}-{span[1].GetString()}" : "-",
        route.GetProperty("label").GetString(),
        route.TryGetProperty("path", out var path) ? path.GetString() : route.GetProperty("pathSha256").GetString());

    private static string Actual(WorkoutRoute route, DayZone zone)
    {
        var path = route.Path();
        return string.Join(
            '|',
            Text(route.StartUs),
            Text(route.EndUs),
            Text(route.Points.Count),
            Text(route.FirstUs),
            Text(route.LastUs),
            route.Activity ?? "-",
            route.WorkoutSpan is { } span ? $"{Text(span.StartUs)}-{Text(span.EndUs)}" : "-",
            route.Label(zone),
            path.Length <= 200 ? path : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path))));
    }

    private static IEnumerable<DecryptedSample> Samples(JsonElement list) =>
        list.EnumerateArray().Select(s => new DecryptedSample(
            Long(s.GetProperty("startUs")),
            s.TryGetProperty("endUs", out var end) ? Long(end) : 0,
            s.GetProperty("payload").GetString(),
            Shortened: false,
            Uuid: s.TryGetProperty("uuid", out var uuid) ? Guid.Parse(uuid.GetString()!) : default));

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static long Long(JsonElement text) => long.Parse(text.GetString()!, CultureInfo.InvariantCulture);

    private static JsonElement Load()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root(), "test", "vectors", "context-routes.json")));
        return document.RootElement.Clone();
    }
}
