// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Writes;

/// <summary>One entry of the writable-type allow-list: how a value of the type must look.</summary>
/// <param name="IsCategory">A category type takes one of <paramref name="Values"/>; a quantity type a number in <paramref name="Unit"/>.</param>
/// <param name="Unit">The only unit a quantity accepts, in HealthKit unit syntax; null for a category.</param>
/// <param name="Min">The smallest accepted quantity, inclusive.</param>
/// <param name="Max">The largest accepted quantity, inclusive.</param>
/// <param name="Values">The accepted raw values of a category type; empty for a quantity.</param>
/// <param name="MaxDuration">The longest span from start to end; zero means start must equal end.</param>
/// <param name="NeedsCycleStart">A write must say whether the sample begins a menstrual cycle; other types must not.</param>
/// <param name="NeverStartsCycle">Raw values that cannot begin a cycle (no flow); null when there are none.</param>
public sealed record WritableType(
    bool IsCategory, string? Unit, double Min, double Max, IReadOnlyList<int> Values, TimeSpan MaxDuration,
    bool NeedsCycleStart = false, IReadOnlyList<int>? NeverStartsCycle = null)
{
    public override string ToString() => nameof(WritableType);
}
