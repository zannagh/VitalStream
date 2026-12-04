// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Credentials;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// The server's checks of a requested write: the type is on the allow-list and not blocked, the unit is the type's one
/// unit (none for a category), the value is in range (a listed raw value for a category), the span is no longer than
/// the type allows, and the sample starts no earlier than 30 days ago and ends no later than a day from now. Menstrual
/// flow must say whether the sample begins a cycle ("none" cannot); no other type may.
/// </summary>
public static class WriteRules
{
    private const long MicrosPerTick = 10;

    public static bool IsValid(WriteRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (WriteTiers.IsBlocked(request.Type) || !WritableTypes.TryGet(request.Type, out var writable) || !double.IsFinite(request.Value))
        {
            return false;
        }

        return writable.NeedsCycleStart == request.CycleStart.HasValue
            && IsValueValid(writable, request.Value, request.Unit)
            && !(request.CycleStart == true && writable.NeverStartsCycle?.Contains((int)request.Value) == true)
            && IsSpanValid(writable, request.StartUs, request.EndUs, now);
    }

    /// <summary>The tier of a type that passed <see cref="IsValid"/>.</summary>
    public static WriteTier TierOf(string type) => WriteTiers.IsRestricted(type) ? WriteTier.Restricted : WriteTier.Standard;

    private static bool IsValueValid(WritableType writable, double value, string? unit)
    {
        if (writable.IsCategory)
        {
            return string.IsNullOrEmpty(unit) && value == Math.Floor(value) && writable.Values.Contains((int)Math.Clamp(value, int.MinValue, int.MaxValue));
        }

        return string.Equals(unit, writable.Unit, StringComparison.Ordinal) && value >= writable.Min && value <= writable.Max;
    }

    private static bool IsSpanValid(WritableType writable, long startUs, long endUs, DateTimeOffset now)
    {
        var earliest = ToMicros(now - WritePolicy.MaxPast);
        var latest = ToMicros(now + WritePolicy.MaxFuture);
        return startUs >= earliest && endUs <= latest && endUs >= startUs && endUs - startUs <= writable.MaxDuration.Ticks / MicrosPerTick;
    }

    private static long ToMicros(DateTimeOffset time) => (time.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / MicrosPerTick;
}
