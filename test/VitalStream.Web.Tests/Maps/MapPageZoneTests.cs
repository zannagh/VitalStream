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
        browser.SetCookie(DayZone.CookieName, Zone);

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
