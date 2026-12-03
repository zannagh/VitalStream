// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Maps;

/// <summary>
/// One location for the map. <see cref="Kind"/> is one of the fixed words of the payload format, never a phone's own
/// text. Never prints its values.
/// </summary>
public sealed record LocationPoint(long AtUs, double Latitude, double Longitude, double? AccuracyMeters, string Kind)
{
    public override string ToString() => nameof(LocationPoint);
}
