// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Maps;

/// <summary>
/// The workout routes that run in a day, in time order, also one that started the day before.
/// <see cref="Incomplete"/> says that some of their points are not here: left out for the budget, by the phone, or
/// unreadable. Never prints its values.
/// </summary>
public sealed record DayRoutes(IReadOnlyList<WorkoutRoute> Routes, bool Incomplete)
{
    public static DayRoutes None { get; } = new([], false);

    /// <summary>Gets the start of the day; a route's start or end row is shown only on the day it falls in.</summary>
    public long FromUs { get; init; } = long.MinValue;

    /// <summary>Gets the end of the day (exclusive).</summary>
    public long BeforeUs { get; init; } = long.MaxValue;

    /// <summary>Whether <paramref name="us"/> is in the day.</summary>
    public bool InDay(long us) => us >= FromUs && us < BeforeUs;

    /// <summary>The index of the first route whose window holds <paramref name="us"/>, or -1.</summary>
    public int Covering(long us)
    {
        for (var i = 0; i < Routes.Count; i++)
        {
            if (Routes[i].Covers(us))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// The route that holds <paramref name="point"/> back, or -1: one whose window holds it, unless it marks a workout's
    /// start or end, which is never hidden.
    /// </summary>
    public int HoldingBack(LocationPoint point)
    {
        ArgumentNullException.ThrowIfNull(point);
        return point.Kind is ContextEventText.WorkoutStart or ContextEventText.WorkoutEnd ? -1 : Covering(point.AtUs);
    }

    /// <summary>How many of <paramref name="points"/> each route's window hides: the one count map and timeline show.</summary>
    public int[] Hidden(IEnumerable<LocationPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        var hidden = new int[Routes.Count];
        foreach (var at in points.Select(HoldingBack).Where(i => i >= 0))
        {
            hidden[at]++;
        }

        return hidden;
    }

    public override string ToString() => nameof(DayRoutes);
}
