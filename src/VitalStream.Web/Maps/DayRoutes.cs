// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Maps;

/// <summary>
/// A day's workout routes in time order. <see cref="Incomplete"/> says that some of their points are not here: left
/// out for the budget, by the phone, or unreadable. Never prints its values.
/// </summary>
public sealed record DayRoutes(IReadOnlyList<WorkoutRoute> Routes, bool Incomplete)
{
    public static DayRoutes None { get; } = new([], false);

    public override string ToString() => nameof(DayRoutes);
}
