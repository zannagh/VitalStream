// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;

namespace VitalStream.Web.Maps;

/// <summary>
/// One location for the map. <see cref="Kind"/> is one of the fixed words of the payload format, never a phone's own
/// text. Never prints its values.
/// </summary>
public sealed record LocationPoint(long AtUs, double Latitude, double Longitude, double? AccuracyMeters, string Kind)
{
    /// <summary>Gets the movement of a track point: walking, running, cycling or driving; null when unknown.</summary>
    public string? Activity { get; init; }

    /// <summary>Gets the speed in m/s, when the phone knew it.</summary>
    public double? Speed { get; init; }

    /// <summary>Gets the movement and speed as text, each after a comma, or nothing.</summary>
    public string Motion =>
        (Activity is { } activity ? ", " + activity : string.Empty)
        + (Speed is { } speed ? string.Create(CultureInfo.InvariantCulture, $", {speed:0.0} m/s") : string.Empty);

    public override string ToString() => nameof(LocationPoint);
}
