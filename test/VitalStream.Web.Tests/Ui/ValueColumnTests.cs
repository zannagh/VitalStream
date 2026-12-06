// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using VitalStream.Crypto.TypeGroups;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Ui;

/// <summary>
/// The shared <c>test/vectors/value-column.json</c>: the server's pages are the reference, and the browser's
/// (wwwroot/js/sealed, test/js/sealed-format.test.mjs) must show the same.
/// </summary>
public sealed class ValueColumnTests
{
    private static readonly JsonElement Fixture = Load();

    public static TheoryData<string> PayloadNames() => Names("payloads", "name");

    [Theory]
    [MemberData(nameof(PayloadNames))]
    public void Payload_ShowsThePublishedValueAndContent(string name)
    {
        var entry = Fixture.GetProperty("payloads").EnumerateArray().Single(e => e.GetProperty("name").GetString() == name);
        var payload = entry.GetProperty("payload").GetString()!;

        Assert.Equal(entry.GetProperty("value").GetString(), PayloadSummary.Read(payload));
        Assert.Equal(entry.GetProperty("content").GetString(), SampleContent.Text(payload, shortened: false));
    }

    [Fact]
    public void Times_AreWrittenAsPublished()
    {
        foreach (var entry in Fixture.GetProperty("times").EnumerateArray())
        {
            var microseconds = long.Parse(entry.GetProperty("us").GetString()!, CultureInfo.InvariantCulture);
            Assert.Equal(entry.GetProperty("text").GetString(), SampleTime.Text(microseconds));
        }
    }

    [Fact]
    public void Names_AreThePublishedOnes_ForEveryTypeTheServerKnows()
    {
        var names = Fixture.GetProperty("names").EnumerateArray()
            .ToDictionary(e => e.GetProperty("type").GetString()!, e => e.GetProperty("name").GetString()!, StringComparer.Ordinal);

        Assert.All(Vs1TypeGroups.GroupByType.Keys, type => Assert.True(names.ContainsKey(type), type));
        Assert.All(names, pair => Assert.Equal(pair.Value, TypeNames.For(pair.Key)));
    }

    private static TheoryData<string> Names(string list, string field)
    {
        var data = new TheoryData<string>();
        foreach (var entry in Fixture.GetProperty(list).EnumerateArray())
        {
            data.Add(entry.GetProperty(field).GetString()!);
        }

        return data;
    }

    private static JsonElement Load()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root(), "test", "vectors", "value-column.json")));
        return document.RootElement.Clone();
    }
}
