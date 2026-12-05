// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Maps;

/// <summary>
/// The figures that mark a workout's start (running) and end (walking): stroked paths on a 24-unit square, drawn inline
/// by the timeline and, with the same data, by the map's script (<c>wwwroot/js/map/routes.js</c>).
/// </summary>
public static class WorkoutIcons
{
    public const string Running = "M17 4a2 2 0 1 1-4 0a2 2 0 1 1 4 0ZM14 7l-3 6M7 9l4-2l3 3l3 1M11 13l4 3l-1 5M11 13l-3 4H4";

    public const string Walking = "M15 4a2 2 0 1 1-4 0a2 2 0 1 1 4 0ZM13 7v7M9 12l4-4l3 4M13 14l-3 7M13 14l3 7";
}
