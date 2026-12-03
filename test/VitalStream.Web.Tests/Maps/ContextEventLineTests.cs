// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Maps;

/// <summary>One event of the timeline. Every payload is made up.</summary>
public sealed class ContextEventLineTests
{
    [Fact]
    public void AnArrival_ReadsAsOne_WithItsPlaceAndMinute()
    {
        var line = Line("""{"location":{"latitude":1.5,"longitude":-2.25,"accuracyMeters":20.4,"source":"visitArrival","timeMicros":3660000000}}""");

        Assert.Equal(("01:01", "Arrived", "1.50000, -2.25000, within 20 m", "visitArrival"), (line.Time, line.Title, line.Detail, line.Style));
    }

    [Fact]
    public void ADeviceEvent_KeepsANetworkNameWithCommasWhole()
    {
        var line = Line("""{"device":{"event":"wifiConnected","network":"a, b","networkIsName":true}}""");

        Assert.Equal(("Wi-Fi connected", "network a, b", "device"), (line.Title, line.Detail, line.Style));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nonsense")]
    [InlineData("""{"location":{"latitude":91,"longitude":0}}""")]
    public void WhatCannotBeRead_SaysSo_AndNothingIsPrinted(string? payload)
    {
        var line = Line(payload);

        Assert.Equal((ContextEventText.Unreadable, string.Empty), (line.Title, line.Detail));
        Assert.Equal(nameof(ContextEventLine), line.ToString());
    }

    private static ContextEventLine Line(string? payload) =>
        ContextEventLine.Of(new DecryptedSample(0, 0, payload, Shortened: false));
}
