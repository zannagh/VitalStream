// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Core.Tests;
using VitalStream.Web.Reader;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;

namespace VitalStream.Web.Tests.Ui;

/// <summary>The data and home pages of an account whose phone holds the keys: a frame the browser reader fills, no passphrase.</summary>
[Trait("Db", "Postgres")]
public sealed class SealedDataPageTests
{
    [PostgresFact]
    public async Task DataPage_RendersTheFrameForTheBrowserReader_AndAsksForNoPassphrase()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await WithBrowserAsync(host);
        var assets = host.Factory.Services.GetRequiredService<ReaderAssets>();

        // Attribute values are HTML-encoded ("+" in the integrity becomes "&#x2B;"); a browser reads them decoded.
        var page = WebUtility.HtmlDecode(await (await browser.GetAsync("/data")).Content.ReadAsStringAsync());

        Assert.Contains($"data-user-id=\"{userId}\"", page, StringComparison.Ordinal);
        Assert.Contains($"src=\"{assets.Reader.Path}\" integrity=\"{assets.Reader.Integrity}\"", page, StringComparison.Ordinal);
        Assert.Contains("src=\"/js/sealed/data.js\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("/unlock", page, StringComparison.Ordinal);

        // Every part data.js looks up is there exactly once, apart from the chart's own parts.
        foreach (var name in new[] { "status", "form", "type", "day", "days", "title", "more", "table", "rows", "cache", "cache-on", "cache-status" })
        {
            Assert.Equal(1, Regex.Count(page, $"data-part=\"sealed-{name}\""));
        }

        // The cache setting says plainly what a copied browser profile can open offline.
        Assert.Contains("someone with a copy of this browser's profile", page, StringComparison.Ordinal);

        Assert.Equal(1, Regex.Count(page, "data-part=\"table\""));
        Assert.True(page.IndexOf("data-sealed-data", StringComparison.Ordinal) < page.IndexOf("data-explorer", StringComparison.Ordinal));

        // Not "closed": lock.js would forget the browser reader's keys on every page of the account.
        Assert.Contains("data-lock=\"reader\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-lock=\"closed\"", page, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task LocationPage_RendersTheFrameAndTheMapTemplate_ForTheBrowserReader()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await WithBrowserAsync(host);

        var page = WebUtility.HtmlDecode(await (await browser.GetAsync("/context")).Content.ReadAsStringAsync());

        Assert.Contains($"data-sealed-context data-user-id=\"{userId}\"", page, StringComparison.Ordinal);
        Assert.Contains("src=\"/js/sealed/context.page.js\"", page, StringComparison.Ordinal);
        foreach (var name in new[] { "status", "form", "day", "zone", "note", "map", "slot", "events", "summary", "rows" })
        {
            Assert.Equal(1, Regex.Count(page, $"data-part=\"sealed-{name}\""));
        }

        // The map's frame sits in a template, with an empty list of points, for the script to copy and fill.
        Assert.Matches("<template data-part=\"sealed-map\"><section class=\"map\" data-map", page);
        Assert.Contains("<ol data-part=\"points\" hidden></ol>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("/unlock", page, StringComparison.Ordinal);

        // The zone is the browser's own, read by the script: no cookie, no zone named by the server.
        Assert.Contains("reads from the browser itself (Intl)", page, StringComparison.Ordinal);
        Assert.Contains("carries its offset, such as 02:30 +01:00", page, StringComparison.Ordinal);
        Assert.DoesNotContain("cookie", page, StringComparison.Ordinal);
        Assert.DoesNotContain("not shown here yet", page, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task HomePage_PointsToTheApprovedBrowser_InsteadOfUnlocking()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await WithBrowserAsync(host);

        var page = await (await browser.GetAsync("/")).Content.ReadAsStringAsync();

        Assert.Contains("Read in a browser your phone approved", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Unlock your data", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Set up the account", page, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task ServerKeyAccount_KeepsItsPassphrasePages()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await PairedAsync(host);

        var data = await (await browser.GetAsync("/data")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("data-sealed-data", data, StringComparison.Ordinal);
        var context = await (await browser.GetAsync("/context")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-sealed-context", context, StringComparison.Ordinal);
        Assert.DoesNotContain("data-lock=\"reader\"", data, StringComparison.Ordinal);
        Assert.DoesNotContain("/js/sealed/data.js", data, StringComparison.Ordinal);
    }
}
