// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Maps;

/// <summary>
/// One workout route of a day: its own span and its positions in time order. <see cref="Activity"/> and
/// <see cref="WorkoutSpan"/> come from the workout it ran in, when that sample was readable. Never prints its values.
/// </summary>
public sealed record WorkoutRoute(long StartUs, long EndUs, IReadOnlyList<RoutePoint> Points)
{
    /// <summary>Gets the workout's kind, a fixed word of this server, never a phone's text; null without a workout.</summary>
    public string? Activity { get; init; }

    /// <summary>Gets the workout's start and end, when it was readable.</summary>
    public (long StartUs, long EndUs)? WorkoutSpan { get; init; }

    /// <summary>Gets when the first point was recorded.</summary>
    public long FirstUs => At(Points[0]);

    /// <summary>Gets when the last point was recorded.</summary>
    public long LastUs => At(Points[^1]);

    /// <summary>Gets the window in which the route takes precedence over the phone: its workout's, else its own points'.</summary>
    public (long StartUs, long EndUs) Window => WorkoutSpan ?? (FirstUs, LastUs);

    /// <summary>Whether <paramref name="us"/> is in <see cref="Window"/>, both ends included.</summary>
    public bool Covers(long us) => us >= Window.StartUs && us <= Window.EndUs;

    /// <summary>The points as "latitude,longitude" pairs separated by spaces, to about 0.1 m, for the map's script.</summary>
    public string Path() => string.Join(' ', Points.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Latitude:0.######},{p.Longitude:0.######}")));

    /// <summary>The workout's kind and time, else "Workout route" and the route's own time, in <paramref name="zone"/>.</summary>
    public string Label(DayZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var (from, to) = WorkoutSpan ?? (StartUs, EndUs);
        string Clock(long us) => zone.Local(SampleTime.From(us)).ToString("HH:mm", CultureInfo.InvariantCulture);
        return $"{Activity ?? "Workout route"}, {Clock(from)} to {Clock(to)}";
    }

    public override string ToString() => nameof(WorkoutRoute);

    private long At(RoutePoint point) => StartUs + (long)(point.Seconds * 1_000_000);
}
