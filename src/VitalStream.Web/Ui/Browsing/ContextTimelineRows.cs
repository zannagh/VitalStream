// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using VitalStream.Authentication.Browsing;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// The rows of a day's timeline: one per event, but track points that follow each other with at most
/// <see cref="SessionGap"/> between them become one row per session (its movement, its number of points and its time
/// span), so a day with detailed tracking stays readable. The map still shows every point.
/// </summary>
public static class ContextTimelineRows
{
    public const string TrackStyle = "track";

    public static readonly TimeSpan SessionGap = TimeSpan.FromMinutes(10);

    /// <summary>The rows of <paramref name="events"/>, which are in time order.</summary>
    public static IReadOnlyList<ContextEventLine> Of(IEnumerable<DecryptedSample> events, DayZone? zone = null)
    {
        ArgumentNullException.ThrowIfNull(events);
        var rows = new List<ContextEventLine>();
        var session = new List<(ContextEventLine Line, string? Activity)>();
        foreach (var sample in events)
        {
            var line = ContextEventLine.Of(sample, zone);
            var point = line.Style == "activity" ? ContextEventText.PointOf(sample) : null;
            if (session.Count > 0 && (point is null || line.At - session[^1].Line.At > SessionGap))
            {
                rows.Add(Collapse(session));
                session.Clear();
            }

            if (point is not null)
            {
                session.Add((line, point.Activity));
            }
            else
            {
                rows.Add(line);
            }
        }

        if (session.Count > 0)
        {
            rows.Add(Collapse(session));
        }

        return rows;
    }

    // One point stays as it is; more become one row with the movement seen most, the count and the span.
    private static ContextEventLine Collapse(List<(ContextEventLine Line, string? Activity)> session)
    {
        if (session.Count == 1)
        {
            return session[0].Line;
        }

        var (first, last) = (session[0].Line, session[^1].Line);
        var activity = session.Select(s => s.Activity).OfType<string>().GroupBy(a => a).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
        var title = activity is null
            ? string.Create(CultureInfo.InvariantCulture, $"Track, {session.Count} points")
            : string.Create(CultureInfo.InvariantCulture, $"{char.ToUpperInvariant(activity[0])}{activity[1..]}, {session.Count} track points");
        return new ContextEventLine(first.At, title, $"{first.Time} to {last.Time}", TrackStyle) { Offset = first.Offset };
    }
}
