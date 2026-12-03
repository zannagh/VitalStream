// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Maps;

/// <summary>
/// A day's locations in time order. <see cref="Unreadable"/> counts records without a usable position;
/// <see cref="More"/> says that the day holds more than <see cref="DayLocationReader.MaxRecords"/>, of which these are
/// the newest. Never prints its values.
/// </summary>
public sealed record DayLocations(IReadOnlyList<LocationPoint> Points, int Unreadable, bool More)
{
    public override string ToString() => nameof(DayLocations);
}
