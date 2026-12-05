// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using VitalStream.Authentication.Browsing;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// One event of a day's timeline: when, what, the rest, and a style name of the stylesheet. Text only, shown encoded.
/// Never prints its values.
/// </summary>
public sealed record ContextEventLine(DateTimeOffset At, string Title, string Detail, string Style)
{
    private const string DeviceStyle = "device";

    /// <summary>Gets the offset written after a time that comes twice on its day, else nothing.</summary>
    public string Offset { get; init; } = string.Empty;

    public string Time => At.ToString("HH:mm", CultureInfo.InvariantCulture) + Offset;

    public string ExactTime => At.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + Offset;

    /// <summary>Gets a value indicating whether the detail is a position, which pages show only on request.</summary>
    public bool IsPlace => Style is not DeviceStyle and not ContextTimelineRows.TrackStyle && !FromRoute;

    /// <summary>Gets a value indicating whether the detail comes from a workout route (its label, counts), not a position.</summary>
    public bool FromRoute { get; init; }

    /// <summary>The event's line, its time in <paramref name="zone"/> (UTC without one).</summary>
    public static ContextEventLine Of(DecryptedSample sample, DayZone? zone = null)
    {
        ArgumentNullException.ThrowIfNull(sample);
        var here = zone ?? DayZone.Utc;
        var at = here.Local(ContextEventText.TimeOf(sample.Payload) ?? SampleTime.From(sample.StartUs));
        var offset = here.Repeated(at);
        if (ContextEventText.PointOf(sample) is { } point)
        {
            var accuracy = point.AccuracyMeters is { } meters
                ? string.Create(CultureInfo.InvariantCulture, $", within {Math.Round(meters)} m")
                : string.Empty;
            var place = string.Create(CultureInfo.InvariantCulture, $"{point.Latitude:0.00000}, {point.Longitude:0.00000}{accuracy}{point.Motion}");
            return new ContextEventLine(at, TitleOf(point.Kind), place, StyleOf(point.Kind)) { Offset = offset };
        }

        // The event first, then, after the first comma, the network, which may hold commas of its own.
        var text = ContextEventText.Read(sample.Payload);
        var comma = text.IndexOf(", ", StringComparison.Ordinal);
        return new ContextEventLine(at, comma < 0 ? text : text[..comma], comma < 0 ? string.Empty : text[(comma + 2)..], DeviceStyle)
        {
            Offset = offset,
        };
    }

    public override string ToString() => nameof(ContextEventLine);

    // A workout's start and end look like the rows a route gives, with the same figures.
    private static string StyleOf(string kind) => kind switch
    {
        ContextEventText.WorkoutStart => WorkoutTimelineRows.StartStyle,
        ContextEventText.WorkoutEnd => WorkoutTimelineRows.EndStyle,
        _ => kind,
    };

    private static string TitleOf(string kind) => kind switch
    {
        "significantChange" => "Moved",
        "visitArrival" => "Arrived",
        "visitDeparture" => "Left",
        "wifiChange" => "Location at a Wi-Fi change",
        "activity" => "Track point",
        "regionExit" => "Left the area",
        ContextEventText.WorkoutStart => "Workout started",
        ContextEventText.WorkoutEnd => "Workout ended",
        _ => "Location",
    };
}
