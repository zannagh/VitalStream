// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Web.Maps;

namespace VitalStream.Web.Tests.Maps;

/// <summary>What a tile source may be; anything else stops the start.</summary>
public sealed class TileSourceTests
{
    private const string Osm = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";

    [Theory]
    [InlineData(Osm, "https://tile.openstreetmap.org")]
    [InlineData("https://tiles.example.org:8443/map/{z}/{x}/{y}@2x.png?key=made-up", "https://tiles.example.org:8443")]
    public void AnHttpsAddressOfOneHost_NamesItsOrigin(string template, string origin)
    {
        Assert.True(TileSource.TryParse(template, out var source));
        Assert.Equal((template, origin), (source!.Template, source.Origin));
    }

    [Theory]
    [InlineData("http://tile.openstreetmap.org/{z}/{x}/{y}.png")]
    [InlineData("https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png")]
    [InlineData("https://*.example.org/{z}/{x}/{y}.png")]
    [InlineData("https://{z}.example.org/{x}/{y}.png")]
    [InlineData("https://user@tiles.example.org/{z}/{x}/{y}.png")]
    [InlineData("https://tiles.example.org/{z}/{x}.png")]
    [InlineData("https://tiles.example.org/{z}/{x}/{y}/{y}.png")]
    [InlineData("https://tiles.example.org/{z}/{x}/{y}.png#a")]
    [InlineData("https://tiles.example.org/{z}/{x}/{y}.png; script-src *")]
    [InlineData("https://tiles.example.org /{z}/{x}/{y}.png")]
    [InlineData("https://tiles.example.org;x/{z}/{x}/{y}.png")]
    [InlineData("https://Tiles.Example.org/{z}/{x}/{y}.png")]
    [InlineData("https://tiles.example.org\\@evil.example/{z}/{x}/{y}.png")]
    [InlineData("//tiles.example.org/{z}/{x}/{y}.png")]
    [InlineData("/tiles/{z}/{x}/{y}.png")]
    [InlineData(Osm + "\n")]
    [InlineData("https://tiles.example.org/map?z={z}&x={x}&y={y}")]
    [InlineData("https://tiles.example.org/map/{z}/{x}?y={y}")]
    [InlineData("https://tiles.example.org/{z}/{x}/{y}.png?again={z}")]
    public void AnythingElse_IsRefused(string template) => Assert.False(TileSource.TryParse(template, out _));

    [Fact]
    public async Task AWrongSetting_StopsTheStart()
    {
        await using var factory = TestHost.Create("Production", ("VitalStream:Map:TileUrl", "http://tiles.example.org/{z}/{x}/{y}.png"));

        TestHost.RefusedStart<OptionsValidationException>(factory);
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("", null, true)]
    [InlineData(Osm, null, true)]
    [InlineData("https://tiles.example.org/{z}/{x}/{y}.png", null, false)]
    [InlineData("https://tiles.example.org/{z}/{x}/{y}.png", "Made-up credit", true)]
    public void AnotherHost_NeedsItsCredit(string? url, string? attribution, bool valid)
    {
        var result = new MapOptionsValidator().Validate(null, new MapOptions { TileUrl = url, Attribution = attribution });

        Assert.Equal(valid, result.Succeeded);
    }
}
