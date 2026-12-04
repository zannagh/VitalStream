// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.RegularExpressions;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// The time zone a page's days and times are in: the viewer's browser names it in the cookie <see cref="CookieName"/>
/// or <see cref="SecureCookieName"/> (<c>js/zone.js</c>). Without it, or with a name this server does not know, it is UTC, and pages say so.
/// </summary>
public sealed partial class DayZone
{
    public const string CookieName = "vs_zone";

    /// <summary>The name over https, where the prefix keeps other hosts of the domain from setting it.</summary>
    public const string SecureCookieName = "__Host-" + CookieName;

    public const string DayFormat = "yyyy-MM-dd";

    private const int MaxNameChars = 64;

    private readonly TimeZoneInfo zone;

    private DayZone(TimeZoneInfo zone, string name)
    {
        this.zone = zone;
        Name = name;
    }

    public static DayZone Utc { get; } = new(TimeZoneInfo.Utc, "UTC");

    /// <summary>The zone's name as pages show it.</summary>
    public string Name { get; }

    /// <summary>The zone of an IANA name such as <c>Europe/Vienna</c>. The name comes from the browser: anything else is UTC.</summary>
    public static DayZone Of(string? name) =>
        name is { Length: <= MaxNameChars } && ZoneName().IsMatch(name) && TimeZoneInfo.TryFindSystemTimeZoneById(name, out var found)
            ? new DayZone(found, name)
            : Utc;

    /// <summary>The zone the request's cookie names; over https only the prefixed cookie counts.</summary>
    public static DayZone FromCookie(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Of(request.Cookies[request.IsHttps ? SecureCookieName : CookieName]);
    }

    /// <summary>
    /// The offset to write after a time of day that comes twice, when the clocks go back; empty for any other time.
    /// <paramref name="local"/> is a time here.
    /// </summary>
    public string Repeated(DateTimeOffset local) =>
        zone.IsAmbiguousTime(local.DateTime) ? " " + local.ToString("zzz", CultureInfo.InvariantCulture) : string.Empty;

    public DateTimeOffset Local(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, zone);

    public string Text(long microseconds)
    {
        var local = Local(SampleTime.From(microseconds));
        return local.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + Repeated(local);
    }

    /// <summary>The day, as <see cref="DayFormat"/>, that a moment falls on here.</summary>
    public string Day(DateTimeOffset time) => Local(time).ToString(DayFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// The query bounds of one day here, from its first moment to the next day's. Days on which the clocks change are
    /// shorter or longer than 24 hours. False when the text is not a day.
    /// </summary>
    public bool TryRange(string? day, out long fromUs, out long beforeUs)
    {
        (fromUs, beforeUs) = (0, 0);
        if (!DateOnly.TryParseExact(day, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        fromUs = StartOf(parsed);
        beforeUs = parsed < DateOnly.MaxValue ? StartOf(parsed.AddDays(1)) : long.MaxValue;
        return true;
    }

    // Found by converting from UTC, which is exact also where the clocks change at midnight or skip a whole day. The
    // offsets a day before and after are the only two midnight can have.
    private long StartOf(DateOnly day)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue).Ticks;
        var before = OffsetAt(midnight - TimeSpan.TicksPerDay);
        long[] candidates = [UtcTicks(midnight, before), UtcTicks(midnight, OffsetAt(midnight + TimeSpan.TicksPerDay))];

        // Where midnight comes twice, the day starts at the earlier one. Where the clocks jump over it, it never comes:
        // read with the offset from before the jump, it is the moment of the jump.
        var real = candidates.Where(c => Local(At(c)).Ticks == midnight).ToList();
        var start = real.Count > 0 ? real.Min() : candidates[0];
        return (start - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMicrosecond;
    }

    private TimeSpan OffsetAt(long utcTicks) => zone.GetUtcOffset(At(utcTicks));

    private static long UtcTicks(long localTicks, TimeSpan offset) => At(localTicks - offset.Ticks).UtcTicks;

    private static DateTimeOffset At(long utcTicks) => new(Math.Clamp(utcTicks, 0, DateTime.MaxValue.Ticks), TimeSpan.Zero);

    // Parts of letters, digits, "_", "+" and "-" only, so a name can never be a path out of the zone database.
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_+-]*(/[A-Za-z0-9_+-]+){0,2}\\z")]
    private static partial Regex ZoneName();
}
