// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Writes;

/// <summary>A consumer's request to create one sample on the phone.</summary>
/// <param name="IdempotencyKey">The consumer's key; the same key with the same request returns the same write.</param>
/// <param name="Type">The HealthKit type identifier.</param>
/// <param name="StartUs">Start, microseconds since the Unix epoch, UTC.</param>
/// <param name="EndUs">End, microseconds since the Unix epoch, UTC.</param>
/// <param name="Value">The quantity, or the raw value of a category.</param>
/// <param name="Unit">The unit of a quantity; null for a category.</param>
/// <param name="CycleStart">For menstrual flow, whether the sample begins a cycle; null for every other type.</param>
public sealed record WriteRequest(string IdempotencyKey, string Type, long StartUs, long EndUs, double Value, string? Unit, bool? CycleStart = null)
{
    /// <summary>Prints no values: they are health data.</summary>
    public override string ToString() => nameof(WriteRequest);
}
