// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>Sample times for pages. The numbers come from a device, so any 64-bit value must render.</summary>
public static class SampleTime
{
    private static readonly long Earliest = (DateTimeOffset.MinValue - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond;

    private static readonly long Latest = (DateTimeOffset.MaxValue - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond;

    public static DateTimeOffset From(long microseconds) =>
        DateTimeOffset.UnixEpoch.AddTicks(Math.Clamp(microseconds, Earliest, Latest) * TimeSpan.TicksPerMicrosecond);

    public static string Text(long microseconds) => Text(From(microseconds));

    public static string Text(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>
    /// The query bounds for two date fields (<c>yyyy-MM-dd</c>, UTC, both days included, either may be empty). False when
    /// one is not a date or the first is after the last.
    /// </summary>
    public static bool TryRange(string? first, string? last, out long fromUs, out long beforeUs)
    {
        (fromUs, beforeUs) = (long.MinValue, long.MaxValue);
        if (!TryDay(first, out var from) || !TryDay(last, out var to) || from > to)
        {
            return false;
        }

        fromUs = from is { } start ? Microseconds(start) : long.MinValue;
        beforeUs = to is { } end && end < DateOnly.MaxValue ? Microseconds(end.AddDays(1)) : long.MaxValue;
        return true;
    }

    /// <summary>An exact range as <c>from:before</c> in microseconds. False when it is not two numbers in that order.</summary>
    public static bool TryExactRange(string text, out long fromUs, out long beforeUs)
    {
        ArgumentNullException.ThrowIfNull(text);
        (fromUs, beforeUs) = (0, 0);
        var parts = text.Split(':');
        return parts.Length == 2
            && long.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out fromUs)
            && long.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out beforeUs)
            && fromUs < beforeUs;
    }

    private static bool TryDay(string? text, out DateOnly? day)
    {
        day = null;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        var parsed = DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value);
        day = parsed ? value : null;
        return parsed;
    }

    private static long Microseconds(DateOnly day) =>
        (new DateTimeOffset(day, TimeOnly.MinValue, TimeSpan.Zero) - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond;
}
