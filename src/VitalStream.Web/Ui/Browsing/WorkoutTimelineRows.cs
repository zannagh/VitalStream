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

    /// <summary>Slack around a workout's window for its own start and end events, which are fixes of its route.</summary>
    public static readonly TimeSpan EventSlack = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The rows of <paramref name="events"/> with the routes'. A phone's own "workout started" or "ended" event is the row
    /// of the route it belongs to (<see cref="Owner"/>) and gets that route's detail, so there is never a second one.
    /// <paramref name="routeRows"/> is false on the pages after a day's first, so that a route adds its rows once; its
    /// window still holds the phone's points back there. <paramref name="points"/> are the day's, which the map shows:
    /// the hidden counts are of these.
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
        var details = routes.Routes.Select((r, i) => (Start: StartDetail(r, zone, hidden[i]), End: Minutes(r.LastUs - r.FirstUs))).ToList();
        for (var at = 0; at < rows.Count; at++)
        {
            if (rows[at] is { FromRoute: false, Style: StartStyle or EndStyle } row
                && Owner(routes.Routes, row.Style == EndStyle, row.At.ToUnixTimeMilliseconds() * 1000) is >= 0 and var i)
            {
                rows[at] = row with { Detail = row.Style == EndStyle ? details[i].End : details[i].Start, FromRoute = true };
            }
        }

        foreach (var (route, i) in routes.Routes.Select((r, i) => (r, i)).Where(_ => routeRows))
        {
            bool PhoneHas(string kind) => points.Any(p => p.Kind == kind && Owner(routes.Routes, kind == ContextEventText.WorkoutEnd, p.AtUs) == i);
            if (routes.InDay(route.FirstUs) && !PhoneHas(ContextEventText.WorkoutStart))
            {
                rows.Add(Line(zone, route.FirstUs, "Workout started", details[i].Start, StartStyle));
            }

            if (routes.InDay(route.LastUs) && !PhoneHas(ContextEventText.WorkoutEnd))
            {
                rows.Add(Line(zone, route.LastUs, "Workout ended", details[i].End, EndStyle));
            }
        }

        // A stable sort: a row keeps its place among rows of the same time.
        return [.. rows.Select((r, i) => (r, i)).OrderBy(x => x.r.At).ThenBy(x => x.i).Select(x => x.r)];
    }

    /// <summary>
    /// The route a phone's workout start (or, with <paramref name="end"/>, end) event at <paramref name="us"/> belongs
    /// to: of the routes whose workout window holds it, the one whose start (or end) is nearest, so back-to-back workouts
    /// never take each other's events; -1 for none.
    /// </summary>
    public static int Owner(IReadOnlyList<WorkoutRoute> routes, bool end, long us)
    {
        ArgumentNullException.ThrowIfNull(routes);
        var slack = EventSlack.Ticks / TimeSpan.TicksPerMicrosecond;
        var (best, gap) = (-1, long.MaxValue);
        for (var i = 0; i < routes.Count; i++)
        {
            var route = routes[i];
            var distance = Math.Abs(us - (end ? route.LastUs : route.FirstUs));
            if (us >= Math.Min(route.Window.StartUs, route.FirstUs) - slack && us <= Math.Max(route.Window.EndUs, route.LastUs) + slack && distance < gap)
            {
                (best, gap) = (i, distance);
            }
        }

        return best;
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
