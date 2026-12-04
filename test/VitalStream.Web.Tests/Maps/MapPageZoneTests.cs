// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Ui;
using VitalStream.Web.Ui.Browsing;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Maps;

/// <summary>The location page's days in the zone the browser's cookie names. Every payload is made up.</summary>
[Trait("Db", "Postgres")]
public sealed class MapPageZoneTests
{
    // The record starts at the epoch: still 31 December 1969, 14:00, in Honolulu's zone of that day.
    private const string Zone = "Pacific/Honolulu";

    [PostgresFact]
    public async Task TheNewestDay_ItsTimes_AndItsLabels_AreTheViewers()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, browser, phone);
        var utc = await browser.OpenAsync("/context");
        browser.SetCookie(DayZone.SecureCookieName, Uri.EscapeDataString(Zone));

        var local = await browser.OpenAsync("/context");
        var sameDay = await browser.SubmitAsync("/context", "show-context", ("Day", "1969-12-31"));
        var utcDay = await browser.SubmitAsync("/context", "show-context", ("Day", "1970-01-01"));

        Assert.Contains("Day (UTC)", utc.Text, StringComparison.Ordinal);
        Assert.Contains("value=\"1970-01-01\"", utc.Html, StringComparison.Ordinal);
        Assert.Contains("Day (" + Zone + ")", local.Text, StringComparison.Ordinal);
        Assert.All([local, sameDay], page =>
        {
            Assert.Contains("value=\"1969-12-31\"", page.Html, StringComparison.Ordinal);
            Assert.Contains("data-time=\"1969-12-31 14:00:00 " + Zone + "\"", page.Html, StringComparison.Ordinal);
            Assert.Contains("times in " + Zone, page.Text, StringComparison.Ordinal);
            Assert.Contains("class=\"timeline-time\">14:00<", page.Html, StringComparison.Ordinal);
        });
        Assert.Contains("Nothing was recorded", utcDay.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task AFirstVisitInUtc_StaysInUtcFromDayToDay_UntilThePageIsOpenedAgain()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, browser, phone);
        var first = await browser.OpenAsync("/context");
        browser.SetCookie(DayZone.SecureCookieName, Uri.EscapeDataString(Zone));

        var before = await browser.SubmitAsync(
            "/context", "show-context", ("Zone", PageForms.Hidden(first.Html, "Zone")), ("Day", "1970-01-01"), ("Step", "-1"));
        var anew = await browser.OpenAsync("/context");

        Assert.Contains("value=\"1969-12-31\"", before.Html, StringComparison.Ordinal);
        Assert.Contains("Nothing was recorded", before.Text, StringComparison.Ordinal);
        Assert.Contains("Day (UTC)", before.Text, StringComparison.Ordinal);
        Assert.Contains("name=\"Zone\" value=\"UTC\"", before.Html, StringComparison.Ordinal);
        Assert.Contains("for days in " + Zone, before.Text, StringComparison.Ordinal);
        Assert.Contains("Day (" + Zone + ")", anew.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("as the page first showed them", anew.Text, StringComparison.Ordinal);
    }

    [PostgresTheory]
    [InlineData("__Host-vs_zone", "Etc/GMT+5", "Etc/GMT+5")]
    [InlineData("vs_zone", "Etc/GMT+5", "UTC")]
    public async Task OverHttps_OnlyThePrefixedCookieNamesTheZone_AsABrowserEncodesIt(string cookie, string value, string shown)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, browser, phone);
        browser.SetCookie(cookie, Uri.EscapeDataString(value));

        var page = await browser.OpenAsync("/context");

        Assert.Contains("Day (" + shown + ")", System.Net.WebUtility.HtmlDecode(page.Text), StringComparison.Ordinal);
    }

    private static async Task UploadAsync(IdentityHost host, Guid userId, Browser browser, SyntheticPhone phone)
    {
        using var enabled = await browser.PostAsync("/account/context/enable");
        enabled.EnsureSuccessStatusCode();
        var (batch, dataKey) = await SyntheticBatch.SealAsync(
            host,
            userId,
            [Guid.NewGuid()],
            group: "location",
            type: "VitalStreamContextLocation",
            payload: _ => """{"location":{"latitude":0.5,"longitude":-30.5}}""");
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);
    }
}
