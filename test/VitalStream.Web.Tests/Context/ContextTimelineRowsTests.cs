// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Context;

/// <summary>Track points of a session become one timeline row; everything else keeps its own.</summary>
public sealed class ContextTimelineRowsTests
{
    private static readonly long Start = new DateTimeOffset(2026, 6, 10, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1000;

    [Fact]
    public void ASessionsTrackPoints_BecomeOneRow_BetweenTheEventsAroundIt()
    {
        DecryptedSample[] day =
        [
            Point(0, "visitDeparture"),
            .. Enumerable.Range(1, 30).Select(i => Point(i, "activity", "walking")),
            Point(31, "activity", "running"),
            Point(32, "visitArrival"),
        ];

        var rows = ContextTimelineRows.Of(day);

        Assert.Equal(["Left", "Walking, 31 track points", "Arrived"], rows.Select(r => r.Title));
        Assert.Equal("09:01 to 09:31", rows[1].Detail);
        Assert.False(rows[1].IsPlace);
    }

    [Fact]
    public void AGapOfMoreThanTenMinutes_StartsANewSession_AndASinglePointStaysAsItIs()
    {
        DecryptedSample[] day = [Point(0, "activity", "cycling"), Point(1, "activity", "cycling"), Point(20, "activity")];

        var rows = ContextTimelineRows.Of(day);

        Assert.Equal(["Cycling, 2 track points", "Track point"], rows.Select(r => r.Title));
        Assert.True(rows[1].IsPlace);
    }

    [Fact]
    public void AWifiEventBetweenTrackPoints_KeepsItsRow_AndDoesNotSplitTheSession()
    {
        DecryptedSample[] day = [Point(0, "activity", "walking"), Device(1), Point(2, "activity", "walking"), Point(3, "activity", "walking")];

        var rows = ContextTimelineRows.Of(day);

        Assert.Equal(["Walking, 3 track points", "Wi-Fi connected"], rows.Select(r => r.Title));
        Assert.Equal("09:00 to 09:03", rows[0].Detail);
    }

    private static DecryptedSample Device(int minute)
    {
        const string payload = """{"device":{"event":"wifiConnected"}}""";
        return new DecryptedSample(Start + (minute * 60_000_000L), Start + (minute * 60_000_000L), payload, Shortened: false);
    }

    private static DecryptedSample Point(int minute, string source, string? activity = null)
    {
        var kind = activity is null ? string.Empty : $",\"activityKind\":\"{activity}\"";
        var payload = $"{{\"location\":{{\"latitude\":0.001,\"longitude\":0.002,\"accuracyMeters\":5,\"source\":\"{source}\"{kind}}}}}";
        return new DecryptedSample(Start + (minute * 60_000_000L), Start + (minute * 60_000_000L), payload, Shortened: false);
    }
}
