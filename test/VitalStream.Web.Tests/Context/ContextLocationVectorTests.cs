// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Authentication.Browsing;
using VitalStream.Crypto.TypeGroups;
using VitalStream.Web.Tests.Ui;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Context;

/// <summary><c>test/vectors/vs1/context-location.json</c>, which the Swift client seals byte for byte.</summary>
public sealed class ContextLocationVectorTests
{
    public static IEnumerable<object[]> Names => Cases().Select(c => new object[] { c.GetProperty("name").GetString()! });

    [Theory]
    [MemberData(nameof(Names))]
    public void EveryCase_ReadsAsItsTitleAndText_AndItsTypeIsInItsGroup(string name)
    {
        var item = Cases().Single(c => c.GetProperty("name").GetString() == name);
        var payload = item.GetProperty("payload").GetString()!;
        var sample = new DecryptedSample(0, 0, payload, Shortened: false);

        Assert.Equal(448, System.Text.Encoding.UTF8.GetByteCount(payload));
        Assert.Equal(item.GetProperty("text").GetString(), ContextEventText.Read(payload));
        Assert.Equal(item.GetProperty("title").GetString(), ContextEventLine.Of(sample).Title);
        Assert.Equal(item.GetProperty("source").GetString(), ContextEventText.PointOf(sample)!.Kind);
        Assert.True(Vs1TypeGroups.TryGetGroup(item.GetProperty("type").GetString()!, out var group));
        Assert.Equal(item.GetProperty("group").GetString(), group);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void EveryPayload_HasSortedKeys_ZeroPadding_AndTheTypeItsSourceGives(string name)
    {
        var item = Cases().Single(c => c.GetProperty("name").GetString() == name);
        using var payload = JsonDocument.Parse(item.GetProperty("payload").GetString()!);
        var root = payload.RootElement;
        var location = root.GetProperty("location");

        Assert.Equal(["kind", "location", "pad"], root.EnumerateObject().Select(p => p.Name));
        var keys = location.EnumerateObject().Select(p => p.Name).ToList();
        Assert.Equal(keys.Order(StringComparer.Ordinal), keys);
        var pad = root.GetProperty("pad").GetString()!;
        Assert.True(pad.Length > 0 && pad.All(c => c == '0'));
        var expected = location.GetProperty("source").GetString() switch
        {
            "visitArrival" or "visitDeparture" => "VitalStreamContextVisit",
            "activity" => "VitalStreamContextTrack",
            "workoutStart" or "workoutEnd" => "VitalStreamContextWorkout",
            _ => "VitalStreamContextLocation",
        };
        Assert.Equal(expected, item.GetProperty("type").GetString());
    }

    [Fact]
    public void AnUnknownActivityAndAnImpossibleSpeed_AreLeftOut()
    {
        const string payload = """{"location":{"latitude":0.001,"longitude":0.002,"accuracyMeters":5,"source":"activity","activityKind":"<b>flying</b>","speed":-3}}""";

        Assert.Equal("Location 0.00100, 0.00200, within 5 m (track point)", ContextEventText.Read(payload));
        Assert.Equal("0.00100, 0.00200, within 5 m", ContextEventLine.Of(new DecryptedSample(0, 0, payload, Shortened: false)).Detail);
    }

    private static IEnumerable<JsonElement> Cases()
    {
        var path = Path.Combine(RepositoryPaths.Root(), "test", "vectors", "vs1", "context-location.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return [.. document.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.Clone())];
    }
}
