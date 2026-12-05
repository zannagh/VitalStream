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
    public void OverTheBudget_EveryRouteIsThinnedEvenly_KeepingItsFirstAndLastPoint()
    {
        var rows = Enumerable.Range(0, DayRouteReader.MaxPoints).Select(i => ((double)i, 0.001)).ToArray();
        var first = DayRouteReader.Assemble([Chunk(Guid.NewGuid(), 0, rows)]).Routes[0];
        var second = DayRouteReader.Assemble([Chunk(Guid.NewGuid(), 0, (0, 0.002), (1, 0.003), (2, 0.004))]).Routes[0];

        var (routes, thinned) = DayRouteReader.Thin([first, second]);

        Assert.True(thinned);
        Assert.Equal(2, routes.Count);
        Assert.InRange(routes.Sum(r => r.Points.Count), 2, DayRouteReader.MaxPoints);
        Assert.Equal([first.FirstUs, first.LastUs], [routes[0].FirstUs, routes[0].LastUs]);
        Assert.Equal([0.002, 0.004], [routes[1].Points[0].Latitude, routes[1].Points[^1].Latitude]);
        Assert.False(DayRouteReader.Thin([second]).Thinned);
    }

    [Fact]
    public void AFixSlightlyBeforeTheRoutesStart_IsKept_AndOneFarBeforeIsNot()
    {
        var (routes, incomplete) = DayRouteReader.Assemble([Chunk(Guid.NewGuid(), 0, (-3, 0.001), (60, 0.002), (-3600, 0.003))]);

        Assert.Equal(Start - 3_000_000, routes[0].FirstUs);
        Assert.Equal(2, routes[0].Points.Count);
        Assert.True(incomplete);
    }

    [Fact]
    public void OfOverlappingWorkouts_TheOneOverlappingTheRouteMost_NamesIt()
    {
        var route = new WorkoutRoute(Start, Start + (60 * Minute), [new RoutePoint(0, 0.001, 0.002)]);
        DecryptedSample[] workouts =
        [
            Workout(13, Start - (30 * Minute), Start + (10 * Minute)),
            Workout(37, Start + (5 * Minute), Start + (55 * Minute)),
            Workout(52, Start + (61 * Minute), Start + (90 * Minute)),
        ];

        var named = DayRouteReader.WithWorkout(route, workouts);

        Assert.Equal("Running", named.Activity);
        Assert.Equal((Start + (5 * Minute), Start + (55 * Minute)), named.WorkoutSpan);
        Assert.Same(route, DayRouteReader.WithWorkout(route, [workouts[2]]));
    }

    [Fact]
    public void TheWindow_IsTheWorkoutsWhenReadable_ElseTheRoutesPoints_BothEndsIncluded()
    {
        var route = new WorkoutRoute(Start, Start + (30 * Minute), [new RoutePoint(60, 0.001, 0.002), new RoutePoint(1200, 0.002, 0.002)]);
        var withWorkout = route with { WorkoutSpan = (Start - Minute, Start + (25 * Minute)) };

        Assert.Equal([false, true, true, false], new[] { route.FirstUs - 1, route.FirstUs, route.LastUs, route.LastUs + 1 }.Select(route.Covers));
        Assert.Equal([false, true, true, false], new[] { Start - Minute - 1, Start - Minute, Start + (25 * Minute), Start + (25 * Minute) + 1 }.Select(withWorkout.Covers));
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
    public void TheTimeline_HasAStartAndAnEndRow_AndHoldsBackThePhonesPointsInsideTheWorkout()
    {
        var route = DayRouteReader.Assemble([Chunk(Guid.NewGuid(), 0, (60, 0.001), (1200, 0.002))]).Routes[0] with { Activity = "Running" };
        DecryptedSample[] day = [Point(0), Point(5), Point(10), Device(15), Point(40)];

        var rows = WorkoutTimelineRows.Of(day, new DayRoutes([route], Incomplete: false), Points(day), DayZone.Utc);

        Assert.Equal(["Location", "Workout started", "Wi-Fi connected", "Workout ended", "Location"], rows.Select(r => r.Title));
        Assert.Equal(WorkoutTimelineRows.StartStyle, rows[1].Style);
        Assert.Equal("09:01", rows[1].Time);
        Assert.Contains("Running, 09:00 to 09:30, 2 route points; 2 phone points hidden during the workout", rows[1].Detail, StringComparison.Ordinal);
        Assert.Equal("09:20", rows[3].Time);
        Assert.False(rows[1].IsPlace || rows[3].IsPlace);
    }

    [Fact]
    public void OnALaterPage_TheRouteHasNoRows_ButStillHoldsBackThePhonesPoints()
    {
        var route = DayRouteReader.Assemble([Chunk(Guid.NewGuid(), 0, (60, 0.001), (1200, 0.002))]).Routes[0];

        var rows = WorkoutTimelineRows.Of([Point(0), Point(5)], new DayRoutes([route], Incomplete: false), Points([Point(0), Point(5)]), DayZone.Utc, routeRows: false);

        Assert.Equal(["Location"], rows.Select(r => r.Title));
    }

    [Fact]
    public void ARouteAcrossMidnight_OnTheNextDay_HasOnlyItsEndRow_AndHoldsBackThatDaysPoints()
    {
        var route = DayRouteReader.Assemble([Chunk(Guid.NewGuid(), 0, (0, 0.001), (1800, 0.002))]).Routes[0];
        var nextDay = new DayRoutes([route], Incomplete: false) { FromUs = Start + (10 * Minute), BeforeUs = Start + (24 * 60 * Minute) };

        var rows = WorkoutTimelineRows.Of([Point(20), Point(40)], nextDay, Points([Point(20), Point(40)]), DayZone.Utc);

        Assert.Equal(["Workout ended", "Location"], rows.Select(r => r.Title));
        Assert.Equal(new[] { 1 }, nextDay.Hidden([new LocationPoint(Start + (20 * Minute), 0, 0, null, "other"), new LocationPoint(Start + (40 * Minute), 0, 0, null, "other")]));
    }

    [Fact]
    public void ThePhonesWorkoutEvents_AreTheRoutesRows_NeverASecondOne_AndAreNeverHidden()
    {
        var route = DayRouteReader.Assemble([Chunk(Guid.NewGuid(), 0, (60, 0.001), (1200, 0.002))]).Routes[0] with { Activity = "Running" };
        DecryptedSample[] day = [Mark(1, "workoutStart"), Point(5), Mark(20, "workoutEnd")];

        var rows = WorkoutTimelineRows.Of(day, new DayRoutes([route], Incomplete: false), Points(day), DayZone.Utc);
        var later = WorkoutTimelineRows.Of([Point(30)], new DayRoutes([route], Incomplete: false), Points(day), DayZone.Utc);

        Assert.Equal(["Workout started", "Workout ended"], rows.Select(r => r.Title));
        Assert.Equal([WorkoutTimelineRows.StartStyle, WorkoutTimelineRows.EndStyle], rows.Select(r => r.Style));
        Assert.Contains("Running, 09:00 to 09:30, 2 route points; 1 phone point hidden during the workout", rows[0].Detail, StringComparison.Ordinal);
        Assert.Equal(["Location"], later.Select(r => r.Title));
    }

    [Fact]
    public void BackToBackWorkouts_EachKeepTheirOwnEvents()
    {
        var first = new WorkoutRoute(Start, Start + (30 * Minute), [new RoutePoint(0, 0.001, 0.002), new RoutePoint(1800, 0.002, 0.002)]) { Activity = "Running" };
        var second = new WorkoutRoute(Start + (30 * Minute), Start + (60 * Minute), [new RoutePoint(1, 0.002, 0.002), new RoutePoint(1800, 0.003, 0.002)]) { Activity = "Walking" };
        DecryptedSample[] day = [Mark(0, "workoutStart"), Mark(30, "workoutEnd"), MarkAt(Start + (30 * Minute) + 1_000_000, "workoutStart"), Mark(60, "workoutEnd")];

        var rows = WorkoutTimelineRows.Of(day, new DayRoutes([first, second], Incomplete: false), Points(day), DayZone.Utc);

        Assert.Equal(["Workout started", "Workout ended", "Workout started", "Workout ended"], rows.Select(r => r.Title));
        Assert.StartsWith("Running, 09:00 to 09:30", rows[0].Detail, StringComparison.Ordinal);
        Assert.StartsWith("Walking, 09:30 to 10:00", rows[2].Detail, StringComparison.Ordinal);
        Assert.Equal("after 30 min", rows[1].Detail);
        Assert.Equal(0, WorkoutTimelineRows.Owner([first, second], end: true, Start + (30 * Minute)));
        Assert.Equal(-1, WorkoutTimelineRows.Owner([first, second], end: false, Start + (90 * Minute)));
    }

    [Fact]
    public void WithoutARoute_ThePhonesWorkoutEvents_AreRowsOfTheirOwn_WithTheirPosition()
    {
        DecryptedSample[] day = [Mark(1, "workoutStart"), Mark(20, "workoutEnd")];

        var rows = WorkoutTimelineRows.Of(day, DayRoutes.None, Points(day), DayZone.Utc);

        Assert.Equal(["Workout started", "Workout ended"], rows.Select(r => r.Title));
        Assert.True(rows[0].IsPlace);
        Assert.Equal(WorkoutTimelineRows.StartStyle, rows[0].Style);
    }

    [Fact]
    public void AGapInTheChunks_IsIncomplete_AndAChunkSentTwice_CountsOnce()
    {
        var (gap, series, twice) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        Assert.True(DayRouteReader.Assemble([Chunk(gap, 0, (0, 0.001)), Chunk(gap, 2, (120, 0.003))]).Incomplete);
        var (routes, incomplete) = DayRouteReader.Assemble([Chunk(twice, 0, (0, 0.001)), Chunk(twice, 0, (0, 0.001)), Chunk(twice, 1, (60, 0.002))]);
        Assert.False(incomplete);
        Assert.Equal(2, Assert.Single(routes).Points.Count);
        Assert.False(DayRouteReader.Assemble([Summary(series, chunks: 1), Chunk(series, 0, (0, 0.001))]).Incomplete);
    }

    [Fact]
    public void WithoutRoutes_TheTimelineIsUnchanged()
    {
        DecryptedSample[] day = [Point(0), Device(1)];

        var rows = WorkoutTimelineRows.Of(day, DayRoutes.None, Points(day), DayZone.Utc);

        Assert.Equal(ContextTimelineRows.Of(day).Select(r => r.Title), rows.Select(r => r.Title));
    }

    private static DecryptedSample Workout(int type, long startUs, long endUs) =>
        new(startUs, endUs, $$$"""{"kind":"workout","workoutActivityType":{{{type}}}}""", Shortened: false);

    private static DecryptedSample Summary(Guid series, int chunks, int omitted = 0) =>
        new(Start, Start + (30 * Minute), $$$"""{"kind":"series","series":{"count":3,"chunks":{{{chunks}}},"omitted":{{{omitted}}}}}""", Shortened: false, Uuid: series);

    private static DecryptedSample Chunk(Guid series, int index, params (double Seconds, double Latitude)[] points)
    {
        var rows = string.Join(',', points.Select(p => FormattableString.Invariant($"[{p.Seconds},{p.Latitude},0.002,5,4]")));
        var payload = $$$"""{"kind":"seriesChunk","chunk":{"series":"{{{series}}}","index":{{{index}}},"points":[{{{rows}}}]},"pad":"00"}""";
        return new DecryptedSample(Start, Start + (30 * Minute), payload, Shortened: false, Uuid: Guid.NewGuid());
    }

    private static List<LocationPoint> Points(IEnumerable<DecryptedSample> day) => [.. day.Select(ContextEventText.PointOf).OfType<LocationPoint>()];

    private static DecryptedSample Mark(int minute, string source) => MarkAt(Start + (minute * Minute), source);

    private static DecryptedSample MarkAt(long atUs, string source)
    {
        var payload = $$$"""{"location":{"latitude":0.001,"longitude":0.002,"accuracyMeters":5,"source":"{{{source}}}"}}""";
        return new DecryptedSample(atUs, atUs, payload, Shortened: false);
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
