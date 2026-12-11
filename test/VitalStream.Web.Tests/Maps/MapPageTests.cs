// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Tests;
using VitalStream.Web.Security;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Maps;

/// <summary>The map on the context page: what its policy allows.</summary>
[Trait("Db", "Postgres")]
public sealed class MapPageTests
{
    private static readonly (string, string) On = ("VitalStream:Map:TileUrl", "https://tile.openstreetmap.org/{z}/{x}/{y}.png");

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTheContextPage_AndOnlyWithTilesOn_AllowsTheTileHost(bool on)
    {
        await using var host = IdentityHost.Start(on ? [On] : []);
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        using var stranger = host.NewBrowser();

        foreach (var path in new[] { "/context", "/", "/devices", "/css/map.css", "/js/map/map.js" })
        {
            using var response = await browser.GetAsync(path);
            var expected = on && path == "/context"
                ? SecurityHeadersMiddleware.PolicyWithTiles("https://tile.openstreetmap.org")
                : SecurityHeadersMiddleware.ContentSecurityPolicy;

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(expected, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
            Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        }

        using var redirected = await stranger.GetAsync("/context");
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, Assert.Single(redirected.Headers.GetValues("Content-Security-Policy")));
    }

    [Fact]
    public void ThePolicyWithTiles_AddsOneImageHost_AndNothingElse()
    {
        var policy = SecurityHeadersMiddleware.PolicyWithTiles("https://tiles.example.org");

        Assert.Contains("img-src 'self' data: https://tiles.example.org;", policy, StringComparison.Ordinal);
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, policy.Replace(" https://tiles.example.org", string.Empty, StringComparison.Ordinal));
    }
}
