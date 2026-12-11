// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Tests;
using VitalStream.Web.Security;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Ui;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Maps;

/// <summary>The map on the context page: who gets its points, and what its policy allows. Positions are made up, in the open sea.</summary>
[Trait("Db", "Postgres")]
public sealed class MapPageTests
{
    private const string Tiles = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";

    private const string Latitude = "0.1234567";

    private static readonly (string, string) On = ("VitalStream:Map:TileUrl", Tiles);

    [PostgresFact]
    public async Task TheOwnerUnlocked_GetsThePointsAndAPlainMap_NoTileSourceByDefault()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, browser, phone);

        var page = await ShowAsync(browser);

        Assert.Contains($"data-latitude=\"{Latitude}\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("data-kind=\"visitArrival\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("data-kind=\"other\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("made-up-source", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-tiles", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("openstreetmap", page.Html, StringComparison.Ordinal);
        AssertAboveTheMap(page, "nothing leaves it");
        Assert.DoesNotContain("data-part=\"load\"", page.Html, StringComparison.Ordinal);
        MarkupAssert.NothingInline(page.Html);
        Assert.DoesNotContain(Latitude, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task VisitsAndTrackPoints_AreOnTheMapAndInTheList_WithTheirLabels()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, browser, phone);
        await UploadOneAsync(host, userId, phone, "VitalStreamContextVisit", "\"source\":\"visitDeparture\"");
        await UploadOneAsync(host, userId, phone, "VitalStreamContextTrack", "\"source\":\"activity\",\"activityKind\":\"cycling\",\"speed\":4.2");

        var page = await ShowAsync(browser);

        Assert.Contains("data-kind=\"visitDeparture\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("data-kind=\"activity\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("Track point", page.Text, StringComparison.Ordinal);
        Assert.Contains("cycling, 4.2 m/s", page.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task ALockedSession_AndAnotherAccount_GetNoPoints()
    {
        await using var host = IdentityHost.Start(On);
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, browser, phone);
        var (_, other, _) = await PairedAsync(host);

        var foreign = await ShowAsync(other);
        AccountSetupFlows.Lock(host, userId);
        var locked = await browser.OpenAsync("/context");

        Assert.Contains("Nothing was recorded", foreign.Text, StringComparison.Ordinal);
        Assert.All([foreign, locked], page =>
        {
            Assert.DoesNotContain(Latitude, page.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("data-map", page.Html, StringComparison.Ordinal);
        });
    }

    [PostgresFact]
    public async Task OpeningThePage_ShowsTheNewestDayWithItsMap_WithoutAPress()
    {
        await using var host = IdentityHost.Start(On);
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, browser, phone);

        var page = await browser.OpenAsync("/context");

        Assert.Contains("data-map", page.Html, StringComparison.Ordinal);
        Assert.Contains($"data-latitude=\"{Latitude}\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("value=\"1970-01-01\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain(Latitude, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task TheMapSaysWhatIsMissing_UntilTheScriptRuns()
    {
        await using var host = IdentityHost.Start(On);
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, browser, phone);

        var page = await ShowAsync(browser);

        Assert.Contains("If this stays, the map could not start", page.Text, StringComparison.Ordinal);
        Assert.Contains("<noscript>", page.Html, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task NothingRecorded_SaysWhyThereIsNoMap()
    {
        await using var host = IdentityHost.Start(On);
        var (_, browser, _) = await PairedAsync(host);

        var page = await browser.OpenAsync("/context");

        Assert.Contains("Nothing recorded yet, so there is no map", page.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task TheDayButtons_GoToTheDayBeforeAndAfter_WithoutTheDayInAnAddress()
    {
        await using var host = IdentityHost.Start(On);
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, browser, phone);

        var before = await browser.SubmitAsync("/context", "show-context", ("Day", "1970-01-01"), ("Step", "-1"));
        var after = await browser.SubmitAsync("/context", "show-context", ("Day", "1969-12-31"), ("Step", "1"));

        Assert.Contains("value=\"1969-12-31\"", before.Html, StringComparison.Ordinal);
        Assert.Contains("Nothing was recorded", before.Text, StringComparison.Ordinal);
        Assert.Contains("value=\"1970-01-01\"", after.Html, StringComparison.Ordinal);
        Assert.Contains(">Arrived<", after.Html, StringComparison.Ordinal);
        Assert.Contains("Position<span class=\"sr-only\"> of Arrived at 00:00:00</span>", after.Html, StringComparison.Ordinal);
        Assert.Contains("<details class=\"fold\"><summary>What happened", after.Html.Replace("\n", string.Empty, StringComparison.Ordinal).Replace("    ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Null(after.Location);
    }

    [PostgresFact]
    public async Task WithTiles_TheMapCreditsAndSaysWhatTheServerSees()
    {
        await using var host = IdentityHost.Start(On);
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, browser, phone);

        var page = await ShowAsync(browser);

        Assert.Contains($"data-tiles=\"{Tiles}\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("href=\"https://www.openstreetmap.org/copyright\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("sees your IP address", page.Text, StringComparison.Ordinal);
        Assert.Contains("data-part=\"load\"", page.Html, StringComparison.Ordinal);
        AssertAboveTheMap(page, "Background images are off");
        AssertAboveTheMap(page, "data-part=\"load\"");
        AssertAboveTheMap(page, "see your IP address and which areas you view");
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTheContextPage_AndOnlyWithTilesOn_AllowsTheTileHost(bool on)
    {
        await using var host = IdentityHost.Start(on ? [On] : []);
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        using var stranger = host.NewBrowser();

        foreach (var path in new[] { "/context", "/", "/devices", "/css/map.css", "/js/map/main.js" })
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

    // Above the map and not folded away.
    private static void AssertAboveTheMap(PageResult page, string text)
    {
        var at = page.Html.IndexOf(text, StringComparison.Ordinal);
        var fold = page.Html.IndexOf("How to use the map", StringComparison.Ordinal);
        Assert.InRange(at, 0, page.Html.IndexOf("<canvas", StringComparison.Ordinal));
        Assert.True(at < fold);
    }

    private static async Task<PageResult> ShowAsync(Browser browser) => await browser.SubmitAsync("/context", "show-context", ("Day", "1970-01-01"));

    private static async Task UploadAsync(IdentityHost host, Guid userId, Browser browser, SyntheticPhone phone)
    {
        using var enabled = await browser.PostAsync("/account/context/enable");
        enabled.EnsureSuccessStatusCode();
        string[] sources = ["visitArrival", "made-up-source"];
        var (batch, dataKey) = await SyntheticBatch.SealAsync(
            host,
            userId,
            [Guid.NewGuid(), Guid.NewGuid()],
            group: "location",
            type: "VitalStreamContextLocation",
            payload: i => $$$"""{"location":{"latitude":{{{Latitude}}},"longitude":-30.5,"accuracyMeters":25,"source":"{{{sources[i]}}}"}}""");
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);
    }

    private static async Task UploadOneAsync(IdentityHost host, Guid userId, SyntheticPhone phone, string type, string fields)
    {
        var (batch, dataKey) = await SyntheticBatch.SealAsync(
            host,
            userId,
            [Guid.NewGuid()],
            group: "location",
            type: type,
            payload: _ => $$$"""{"location":{"latitude":0.002,"longitude":-30.5,"accuracyMeters":10,{{{fields}}}}}""");
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);
    }
}
