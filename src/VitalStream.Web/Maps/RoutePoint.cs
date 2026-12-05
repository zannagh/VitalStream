// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Maps;

/// <summary>One position of a workout route, seconds after the route's start. Never prints its values.</summary>
public sealed record RoutePoint(double Seconds, double Latitude, double Longitude)
{
    public override string ToString() => nameof(RoutePoint);
}
