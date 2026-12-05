// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;
using VitalStream.Web.Maps;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Maps;

/// <summary>Workout routes from their chunks, and the timeline rows they make. Positions are made up, near 0,0.</summary>
public sealed class WorkoutRouteTests
{
    private const long Minute = 60_000_000L;

    private static readonly long Start = new DateTimeOffset(2026, 6, 10, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1000;

    [Fact]
    public void ChunksOfOneSeries_AreOneRoute_InChunkOrder_AndCompleteWhenNothingIsMissing()
    {
        var series = Guid.NewGuid();
        DecryptedSample[] samples = [Chunk(series, 1, (1200, 0.003)), Summary(series, chunks: 2), Chunk(series, 0, (0, 0.001), (600, 0.002))];

        var (routes, incomplete) = DayRouteReader.Assemble(samples);

        var route = Assert.Single(routes);
        Assert.Equal([0.001, 0.002, 0.003], route.Points.Select(p => p.Latitude));
        Assert.Equal(Start + (20 * Minute), route.LastUs);
        Assert.False(incomplete);
    }

    [Fact]
    public void AMissingChunk_AnOmittedTail_OrABadPoint_MakeTheDayIncomplete()
    {
        var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        Assert.True(DayRouteReader.Assemble([Summary(a, chunks: 2), Chunk(a, 0, (0, 0.001))]).Incomplete);
        Assert.True(DayRouteReader.Assemble([Summary(b, chunks: 1, omitted: 5), Chunk(b, 0, (0, 0.001))]).Incomplete);
        Assert.True(DayRouteReader.Assemble([Chunk(c, 0, (0, 0.001), (60, 95))]).Incomplete);
        Assert.True(DayRouteReader.Assemble([new DecryptedSample(Start, Start, null, Shortened: false, TooLarge: true)]).Incomplete);
    }

    [Fact]
    public void MoreThanTheBudget_IsCutAtMaxPoints_AndSaysSo()
    {
        var series = Guid.NewGuid();
        var rows = Enumerable.Range(0, DayRouteReader.MaxPoints + 1).Select(i => ((double)i, 0.001)).ToArray();

        var (routes, incomplete) = DayRouteReader.Assemble([Chunk(series, 0, rows)]);

        Assert.Equal(DayRouteReader.MaxPoints, Assert.Single(routes).Points.Count);
        Assert.True(incomplete);
    }

    [Fact]
    public void AWorkoutPayload_NamesItsKind_AndAnythingElseIsNoWorkout()
    {
        Assert.Equal("Walking", WorkoutKinds.Read("""{"kind":"workout","workoutActivityType":52,"durationSeconds":1200}"""));
        Assert.Equal("Workout", WorkoutKinds.Read("""{"kind":"workout","workoutActivityType":9999}"""));
        Assert.Null(WorkoutKinds.Read("""{"kind":"quantity","value":3}"""));
        Assert.Null(WorkoutKinds.Read("not json"));
    }

    [Fact]
    public void TheTimeline_HasAStartAndAnEndRow_AndFoldsThePhonesPointsInsideTheWorkout()
    {
        var series = Guid.NewGuid();
        var route = DayRouteReader.Assemble([Chunk(series, 0, (60, 0.001), (1200, 0.002))]).Routes[0] with { Activity = "Running" };
        DecryptedSample[] day = [Point(0), Point(5), Point(10), Device(15), Point(40)];

        var rows = WorkoutTimelineRows.Of(day, new DayRoutes([route], Incomplete: false), DayZone.Utc);

        Assert.Equal(["Location", "Workout started", "Wi-Fi connected", "Workout ended", "Location"], rows.Select(r => r.Title));
        Assert.Equal(WorkoutTimelineRows.StartStyle, rows[1].Style);
        Assert.Equal("09:01", rows[1].Time);
        Assert.Contains("Running, 09:00 to 09:30, 2 route points; 2 phone points hidden during the workout", rows[1].Detail, StringComparison.Ordinal);
        Assert.Equal("09:20", rows[3].Time);
        Assert.False(rows[1].IsPlace || rows[3].IsPlace);
    }

    [Fact]
    public void WithoutRoutes_TheTimelineIsUnchanged()
    {
        DecryptedSample[] day = [Point(0), Device(1)];

        var rows = WorkoutTimelineRows.Of(day, DayRoutes.None, DayZone.Utc);

        Assert.Equal(ContextTimelineRows.Of(day).Select(r => r.Title), rows.Select(r => r.Title));
    }

    private static DecryptedSample Summary(Guid series, int chunks, int omitted = 0) =>
        new(Start, Start + (30 * Minute), $$$"""{"kind":"series","series":{"count":3,"chunks":{{{chunks}}},"omitted":{{{omitted}}}}}""", Shortened: false, Uuid: series);

    private static DecryptedSample Chunk(Guid series, int index, params (double Seconds, double Latitude)[] points)
    {
        var rows = string.Join(',', points.Select(p => FormattableString.Invariant($"[{p.Seconds},{p.Latitude},0.002,5,4]")));
        var payload = $$$"""{"kind":"seriesChunk","chunk":{"series":"{{{series}}}","index":{{{index}}},"points":[{{{rows}}}]},"pad":"00"}""";
        return new DecryptedSample(Start, Start + (30 * Minute), payload, Shortened: false, Uuid: Guid.NewGuid());
    }

    private static DecryptedSample Point(int minute)
    {
        const string payload = """{"location":{"latitude":0.001,"longitude":0.002,"accuracyMeters":5,"source":"other"}}""";
        return new DecryptedSample(Start + (minute * Minute), Start + (minute * Minute), payload, Shortened: false);
    }

    private static DecryptedSample Device(int minute)
    {
        const string payload = """{"device":{"event":"wifiConnected"}}""";
        return new DecryptedSample(Start + (minute * Minute), Start + (minute * Minute), payload, Shortened: false);
    }
}
