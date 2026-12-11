// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Browsing data through the page. Every payload is made up.</summary>
public sealed class DataPageTests
{
    // Looked for in logs, so it must be text that no timestamp, id or token can contain by chance.
    private const string Canary = "vs-canary-unit";

    private const string Hostile = "<img src=x onerror=alert(1)></code><script>alert(2)</script>";

    [PostgresFact]
    public async Task AnUnlockedSession_SeesTypesValuesAndAChart_ALockedOneNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, i => $$"""{"v":1,"synthetic":true,"value":{{40 + i}}.5,"unit":"{{Canary}}"}""");

        var listed = await browser.OpenAsync("/data");
        var shown = await ShowAsync(browser);
        AccountSetupFlows.Lock(host, userId);
        var locked = await browser.OpenAsync("/data");
        var posted = await browser.SubmitAsync("/data", "show", ("Type", SyntheticBatch.StepType));

        Assert.Contains(SyntheticBatch.StepType, listed.Text, StringComparison.Ordinal);
        Assert.Contains("41.5 " + Canary, shown.Text, StringComparison.Ordinal);
        Assert.Contains("class=\"chart-line\"", shown.Html, StringComparison.Ordinal);
        Assert.Equal(System.Net.HttpStatusCode.OK, shown.Status);
        MarkupAssert.NothingInline(shown.Html);
        Assert.All([locked, posted], page => Assert.DoesNotContain(SyntheticBatch.StepType, page.Html, StringComparison.Ordinal));
        Assert.Contains("This server cannot open your data", posted.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, posted.Html, StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task OpeningThePage_ShowsAGraph_WithTheTypeListFolded_AndShowAboveIt()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, i => $$"""{"v":1,"value":{{40 + i}}.5,"unit":"{{Canary}}"}""");

        var page = await browser.OpenAsync("/data");

        Assert.Contains("class=\"chart-line\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotMatch("<details class=\"picker\"[^>]* open", page.Html);
        Assert.True(page.Html.IndexOf(">Show</button>", StringComparison.Ordinal) < page.Html.IndexOf("data-picker", StringComparison.Ordinal));
        Assert.DoesNotContain(Canary, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task AFirstGraphThatCannotBeRead_SaysSo_AndLeavesTheRestOfThePage()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, i => Canary + i);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Database.ExecuteSqlRawAsync("ALTER TABLE data_keys RENAME TO data_keys_away");
        }

        var page = await browser.OpenAsync("/data");

        Assert.Equal(System.Net.HttpStatusCode.OK, page.Status);
        Assert.Contains("The graph could not be read", page.Text, StringComparison.Ordinal);
        Assert.Contains("data-picker", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task ARouteIsShownAsCountsOnly_NeverAsACoordinate()
    {
        const string Route = "HKWorkoutRouteTypeIdentifier";
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var (batch, dataKey) = await SyntheticBatch.SealAsync(
            host, userId, [Guid.NewGuid()], group: "routes", type: Route,
            payload: _ => """{"kind":"seriesChunk","chunk":{"series":"s","index":0,"points":[[0,52.1234567,13.7654321,30.5,4.2]]}}""");
        using var owned = dataKey;
        await Devices.UploadTests.UploadAsync(phone, batch);

        var shown = await browser.SubmitAsync("/data", "show", ("Type", Route));

        Assert.Contains("chunk 1: 1 point", shown.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("52.1234567", shown.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("13.7654321", shown.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("chart-line", shown.Html, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task AHostilePayload_IsShownAsText()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var unit = Hostile[..20].Replace("\"", string.Empty, StringComparison.Ordinal);
        await UploadAsync(host, userId, phone, i => i == 0 ? Hostile : $$"""{"value":{{i}},"unit":"{{unit}}"}""");

        var shown = await ShowAsync(browser);

        Assert.DoesNotContain("<img", shown.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", shown.Html, StringComparison.Ordinal);
        Assert.Contains(Hostile, shown.Text, StringComparison.Ordinal);
        MarkupAssert.NothingInline(shown.Html);
    }

    [PostgresFact]
    public async Task TheDaysFilter_AndABadRangeIsRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, i => "synthetic" + i);

        var outside = await ShowAsync(browser, ("FirstDay", "1971-01-01"));
        var inside = await ShowAsync(browser, ("FirstDay", "1970-01-01"), ("LastDay", "1970-01-01"));
        var backwards = await ShowAsync(browser, ("FirstDay", "1971-01-01"), ("LastDay", "1970-01-01"));

        Assert.Contains("0 samples", outside.Text, StringComparison.Ordinal);
        Assert.Contains("3 samples", inside.Text, StringComparison.Ordinal);
        Assert.Contains("No chart", inside.Text, StringComparison.Ordinal);
        Assert.Contains("not after the last", backwards.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task AnExactRangeFromTheChart_CountsInsteadOfTheDays_AndTheChartGetsItsFrame()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, i => "synthetic" + i);

        var ranged = await ShowAsync(browser, ("Range", "1000000:2000001"), ("FirstDay", "1971-01-01"));
        var bad = await ShowAsync(browser, ("Range", "2:1"));

        Assert.Contains("2 samples", ranged.Text, StringComparison.Ordinal);
        Assert.Contains("as selected in the chart", ranged.Text, StringComparison.Ordinal);
        Assert.Contains("data-from=\"1000000\" data-before=\"2000001\"", ranged.Html, StringComparison.Ordinal);
        Assert.Contains("src=\"/js/chart/main.js\"", ranged.Html, StringComparison.Ordinal);
        MarkupAssert.NothingInline(ranged.Html);

        // The parts the script empties once the session is locked or the page is left: types, result and table.
        Assert.Equal(4, ranged.Html.Split("data-decrypted").Length - 1);
        Assert.Contains("not after the last", bad.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("data-explorer", bad.Html, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task TheTypeList_IsChargedToTheClientsBudget()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, i => "synthetic" + i);
        var page = await browser.OpenAsync("/data");
        Assert.Contains(SyntheticBatch.StepType, page.Text, StringComparison.Ordinal);

        for (var visit = 0; visit < IdentityLimiters.AuthRequestsPerMinute && page.Html.Contains(SyntheticBatch.StepType, StringComparison.Ordinal); visit++)
        {
            page = await browser.OpenAsync("/data");
        }

        Assert.Contains("Too many attempts", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(SyntheticBatch.StepType, page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Unlock with your passphrase", page.Text, StringComparison.Ordinal);
    }

    private static Task<PageResult> ShowAsync(Browser browser, params (string Name, string Value)[] days) =>
        browser.SubmitAsync("/data", "show", [("Type", SyntheticBatch.StepType), .. days]);

    private static async Task UploadAsync(IdentityHost host, Guid userId, SyntheticPhone phone, Func<int, string> payload)
    {
        var uuids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, uuids, payload: payload);
        using var owned = dataKey;
        await Devices.UploadTests.UploadAsync(phone, batch);
    }
}
