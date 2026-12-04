// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Ui;

/// <summary>The viewer's days, from the zone name their browser sends.</summary>
public sealed class DayZoneTests
{
    private const long HourUs = 3_600_000_000;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Nowhere/Nothing")]
    [InlineData("../../etc/passwd")]
    [InlineData("/etc/localtime")]
    [InlineData("Europe/Vienna\n")]
    [InlineData("<script>")]
    public void AnythingButAKnownZoneName_IsUtc(string? name) => Assert.Same(DayZone.Utc, DayZone.Of(name));

    [Theory]
    [InlineData("UTC", "1970-01-01", 0, 24)]
    [InlineData("Asia/Tokyo", "1970-01-02", 15, 24)]
    [InlineData("America/New_York", "1970-01-01", 5, 24)]
    [InlineData("Europe/Vienna", "1970-01-01", -1, 24)]
    public void ADay_RunsFromItsLocalMidnightToTheNext(string name, string day, int fromHour, int hours)
    {
        Assert.True(DayZone.Of(name).TryRange(day, out var from, out var before));

        Assert.Equal((fromHour * HourUs, (fromHour + hours) * HourUs), (from, before));
    }

    [Theory]
    [InlineData("Europe/Vienna", "2026-03-29", 23)]
    [InlineData("Europe/Vienna", "2026-10-25", 25)]
    [InlineData("America/Havana", "2025-03-09", 23)]
    [InlineData("America/Havana", "2025-11-02", 25)]
    [InlineData("America/Santiago", "2026-04-04", 25)]
    [InlineData("America/Santiago", "2026-09-06", 23)]
    [InlineData("Pacific/Apia", "2011-12-30", 0)]
    public void ADayOnWhichTheClocksChange_IsShorterOrLonger(string name, string day, int hours)
    {
        Assert.True(DayZone.Of(name).TryRange(day, out var from, out var before));

        Assert.Equal(hours * HourUs, before - from);
    }

    [Fact]
    public void TheDayAMomentFallsOn_IsTheViewers()
    {
        var late = new DateTimeOffset(2026, 3, 1, 23, 30, 0, TimeSpan.Zero);

        Assert.Equal(("2026-03-01", "2026-03-02"), (DayZone.Utc.Day(late), DayZone.Of("Europe/Vienna").Day(late)));
    }

    [Fact]
    public void TheHourThatComesTwice_CarriesItsOffset_OnTheTimelineAndTheMap()
    {
        var zone = DayZone.Of("Europe/Vienna");
        var first = new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero);

        var lines = new[] { first, first.AddHours(1), first.AddHours(2) }
            .Select(at => (at - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond)
            .Select(us => (ContextEventLine.Of(new DecryptedSample(us, us, null, false, false, Guid.NewGuid()), zone).Time, zone.Text(us)))
            .ToList();

        Assert.Equal(
            [
                ("02:30 +02:00", "2026-10-25 02:30:00 +02:00"),
                ("02:30 +01:00", "2026-10-25 02:30:00 +01:00"),
                ("03:30", "2026-10-25 03:30:00"),
            ],
            lines);
    }

    [Theory]
    [InlineData("Pacific/Kiritimati")]
    [InlineData("Pacific/Pago_Pago")]
    public void TheEdgesOfTime_AndTextThatIsNoDay_DoNotThrow(string name)
    {
        var zone = DayZone.Of(name);

        Assert.True(zone.TryRange("0001-01-01", out var first, out var second));
        Assert.True(first < second);
        Assert.True(zone.TryRange("9999-12-31", out var last, out var end));
        Assert.True(last < end);
        Assert.NotEmpty(zone.Text(long.MinValue));
        Assert.NotEmpty(zone.Text(long.MaxValue));
        Assert.False(zone.TryRange(null, out _, out _));
        Assert.False(zone.TryRange("tomorrow", out _, out _));
    }
}
