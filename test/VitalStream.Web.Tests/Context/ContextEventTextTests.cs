// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Context;

public sealed class ContextEventTextTests
{
    [Fact]
    public void ALocationPoint_ReadsAsCoordinatesAccuracyAndSource()
    {
        const string payload = """{"kind":"location","location":{"latitude":1.5,"longitude":-2.25,"accuracyMeters":35.4,"source":"visitArrival"}}""";

        Assert.Equal("Location 1.50000, -2.25000, within 35 m (arrived)", ContextEventText.Read(payload));
    }

    [Theory]
    [InlineData("wifiConnected", "Wi-Fi connected")]
    [InlineData("wifiDisconnected", "Wi-Fi disconnected")]
    [InlineData("chargingStarted", "Charging started")]
    [InlineData("chargingStopped", "Charging stopped")]
    public void ADeviceEvent_ReadsAsItsName(string kind, string text)
    {
        Assert.Equal(text, ContextEventText.Read("{\"kind\":\"deviceEvent\",\"device\":{\"event\":\"" + kind + "\"}}"));
    }

    [Fact]
    public void ANetworkIsShownAsAnIdOrAName_AndLongTextIsCut()
    {
        var hashed = ContextEventText.Read("""{"device":{"event":"wifiConnected","network":"ab12","networkIsName":false}}""");
        var named = ContextEventText.Read("""{"device":{"event":"wifiConnected","network":"Home","networkIsName":true}}""");
        var long_ = ContextEventText.Read("{\"device\":{\"event\":\"wifiConnected\",\"network\":\"" + new string('x', 500) + "\",\"networkIsName\":true}}");

        Assert.Equal("Wi-Fi connected, network id ab12", hashed);
        Assert.Equal("Wi-Fi connected, network Home", named);
        Assert.True(long_.Length < 120);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"location":{"latitude":"x","longitude":1}}""")]
    [InlineData("""{"location":{"latitude":95,"longitude":1}}""")]
    [InlineData("""{"device":{"event":"explode"}}""")]
    public void AnythingElse_IsNotReadable(string? payload)
    {
        Assert.Equal(ContextEventText.Unreadable, ContextEventText.Read(payload));
    }

    [Fact]
    public void TheExactTimeComesFromTheSealedRecord()
    {
        var exact = ContextEventText.TimeOf("""{"location":{"latitude":1,"longitude":2,"timeMicros":1700000123456000}}""");

        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_123_456), exact);
        Assert.Null(ContextEventText.TimeOf("{}"));
        Assert.Null(ContextEventText.TimeOf(null));
    }
}
