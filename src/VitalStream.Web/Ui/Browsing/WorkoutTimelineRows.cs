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

    /// <summary>
    /// The rows of <paramref name="events"/> with the routes'. <paramref name="routeRows"/> is false on the pages after a
    /// day's first, so that a route has its rows once; its window still holds the phone's points back there.
    /// </summary>
    public static IReadOnlyList<ContextEventLine> Of(
        IReadOnlyList<DecryptedSample> events,
        DayRoutes routes,
        IReadOnlyList<int> hidden,
        DayZone zone,
        bool routeRows = true)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(hidden);
        ArgumentNullException.ThrowIfNull(zone);
        var kept = events.Where(e => ContextEventText.PointOf(e) is not { } point || routes.Covering(point.AtUs) < 0).ToList();
        var rows = ContextTimelineRows.Of(kept, zone).ToList();
        foreach (var (route, i) in routes.Routes.Select((r, i) => (r, i)).Where(_ => routeRows))
        {
            if (routes.InDay(route.FirstUs))
            {
                rows.Add(Line(zone, route.FirstUs, "Workout started", StartDetail(route, zone, hidden.ElementAtOrDefault(i)), StartStyle));
            }

            if (routes.InDay(route.LastUs))
            {
                rows.Add(Line(zone, route.LastUs, "Workout ended", Minutes(route.LastUs - route.FirstUs), EndStyle));
            }
        }

        // A stable sort: a row keeps its place among rows of the same time.
        return [.. rows.Select((r, i) => (r, i)).OrderBy(x => x.r.At).ThenBy(x => x.i).Select(x => x.r)];
    }

    private static ContextEventLine Line(DayZone zone, long us, string title, string detail, string style)
    {
        var at = zone.Local(SampleTime.From(us));
        return new ContextEventLine(at, title, detail, style) { Offset = zone.Repeated(at) };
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
