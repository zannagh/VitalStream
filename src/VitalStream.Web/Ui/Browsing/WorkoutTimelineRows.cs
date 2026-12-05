// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using VitalStream.Authentication.Browsing;
using VitalStream.Web.Maps;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// A day's timeline with its workout routes: a "Workout started" row at each route's first point and a "Workout ended"
/// row at its last. Inside a route's window the route takes precedence: the phone's location points there are folded
/// into the start row's note; Wi-Fi and charging events keep their rows. Outside the windows the rows are
/// <see cref="ContextTimelineRows"/>'.
/// </summary>
public static class WorkoutTimelineRows
{
    public const string StartStyle = "workout-start";

    public const string EndStyle = "workout-end";

    public static IReadOnlyList<ContextEventLine> Of(IReadOnlyList<DecryptedSample> events, DayRoutes routes, DayZone zone)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(zone);
        var hidden = routes.Routes.Select(_ => 0).ToArray();
        var kept = new List<DecryptedSample>();
        foreach (var sample in events)
        {
            var at = ContextEventText.PointOf(sample)?.AtUs;
            var route = at is { } us ? Covering(routes.Routes, us) : -1;
            if (route < 0)
            {
                kept.Add(sample);
            }
            else
            {
                hidden[route]++;
            }
        }

        var rows = ContextTimelineRows.Of(kept, zone).ToList();
        foreach (var (route, i) in routes.Routes.Select((r, i) => (r, i)))
        {
            rows.Add(Line(zone, route.FirstUs, "Workout started", StartDetail(route, zone, hidden[i]), StartStyle));
            rows.Add(Line(zone, route.LastUs, "Workout ended", Minutes(route.LastUs - route.FirstUs), EndStyle));
        }

        // A stable sort: a row keeps its place among rows of the same time.
        return [.. rows.Select((r, i) => (r, i)).OrderBy(x => x.r.At).ThenBy(x => x.i).Select(x => x.r)];
    }

    /// <summary>The index of the first route whose window holds <paramref name="us"/>, or -1.</summary>
    public static int Covering(IReadOnlyList<WorkoutRoute> routes, long us)
    {
        ArgumentNullException.ThrowIfNull(routes);
        for (var i = 0; i < routes.Count; i++)
        {
            if (routes[i].Covers(us))
            {
                return i;
            }
        }

        return -1;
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
