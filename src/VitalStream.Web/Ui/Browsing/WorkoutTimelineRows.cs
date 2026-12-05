// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using VitalStream.Authentication.Browsing;
using VitalStream.Web.Maps;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// A day's timeline with its workout routes: a "Workout started" row at each route's first point and a "Workout ended"
/// row at its last, each on the day it falls in. Inside a route's window the route takes precedence: the phone's
/// location points there leave the timeline, and the start row says how many of the day's points the map hides for it
/// (<see cref="DayRoutes.Hidden"/>, the map's count). Wi-Fi and charging events keep their rows. Outside the windows the
/// rows are <see cref="ContextTimelineRows"/>'.
/// </summary>
public static class WorkoutTimelineRows
{
    public const string StartStyle = "workout-start";

    public const string EndStyle = "workout-end";

    /// <summary>How near a phone's workout event must be to a route's window to be that route's start or end.</summary>
    public static readonly TimeSpan EventReach = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The rows of <paramref name="events"/> with the routes'. A phone's own "workout started" or "ended" event near a
    /// route is that route's row (it gets the route's detail), so there is never a second one. <paramref name="routeRows"/>
    /// is false on the pages after a day's first, so that a route adds its rows once; its window still holds the phone's
    /// points back there. <paramref name="points"/> are the day's, which the map shows: the hidden counts are of these.
    /// </summary>
    public static IReadOnlyList<ContextEventLine> Of(
        IReadOnlyList<DecryptedSample> events,
        DayRoutes routes,
        IReadOnlyList<LocationPoint> points,
        DayZone zone,
        bool routeRows = true)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(zone);
        var hidden = routes.Hidden(points);
        var kept = events.Where(e => ContextEventText.PointOf(e) is not { } point || routes.HoldingBack(point) < 0).ToList();
        var rows = ContextTimelineRows.Of(kept, zone).ToList();
        foreach (var (route, i) in routes.Routes.Select((r, i) => (r, i)))
        {
            var phoneMarks = points.Any(p => p.Kind is ContextEventText.WorkoutStart or ContextEventText.WorkoutEnd && Near(route, p.AtUs));
            Mark(rows, route, StartStyle, Line(zone, route.FirstUs, "Workout started", StartDetail(route, zone, hidden[i]), StartStyle), routeRows && !phoneMarks && routes.InDay(route.FirstUs));
            Mark(rows, route, EndStyle, Line(zone, route.LastUs, "Workout ended", Minutes(route.LastUs - route.FirstUs), EndStyle), routeRows && !phoneMarks && routes.InDay(route.LastUs));
        }

        // A stable sort: a row keeps its place among rows of the same time.
        return [.. rows.Select((r, i) => (r, i)).OrderBy(x => x.r.At).ThenBy(x => x.i).Select(x => x.r)];
    }

    // The phone's row of this kind near the route takes the route's detail; without one, the route's own row is added
    // when it may be.
    private static void Mark(List<ContextEventLine> rows, WorkoutRoute route, string style, ContextEventLine routeLine, bool add)
    {
        var at = rows.FindIndex(r => r.Style == style && !r.FromRoute && Near(route, r.At.ToUnixTimeMilliseconds() * 1000));
        if (at >= 0)
        {
            rows[at] = rows[at] with { Detail = routeLine.Detail, FromRoute = true };
        }
        else if (add)
        {
            rows.Add(routeLine);
        }
    }

    private static bool Near(WorkoutRoute route, long us)
    {
        var reach = EventReach.Ticks / TimeSpan.TicksPerMicrosecond;
        return us >= Math.Min(route.Window.StartUs, route.FirstUs) - reach && us <= Math.Max(route.Window.EndUs, route.LastUs) + reach;
    }

    private static ContextEventLine Line(DayZone zone, long us, string title, string detail, string style)
    {
        var at = zone.Local(SampleTime.From(us));
        return new ContextEventLine(at, title, detail, style) { Offset = zone.Repeated(at), FromRoute = true };
    }

    private static string StartDetail(WorkoutRoute route, DayZone zone, int hidden)
    {
        var text = string.Create(CultureInfo.InvariantCulture, $"{route.Label(zone)}, {route.Points.Count} route {(route.Points.Count == 1 ? "point" : "points")}");
        return hidden == 0
            ? text
            : string.Create(CultureInfo.InvariantCulture, $"{text}; {hidden} phone {(hidden == 1 ? "point" : "points")} hidden during the workout");
    }

    private static string Minutes(long us) =>
        string.Create(CultureInfo.InvariantCulture, $"after {Math.Round(us / 60_000_000.0)} min");
}
