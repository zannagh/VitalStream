// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>
/// What <c>js/lock.js</c> reads to tell other tabs: a phone-keyed account's pages keep the browser reader, every other
/// page says closed, so the browser forgets its reader keys.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class LockSignalTests
{
    private const string Reader = "data-lock=\"reader\"";

    private const string Closed = "data-lock=\"closed\"";

    [PostgresFact]
    public async Task PhoneKeyedPage_KeepsTheReader_SignedOutAndMisreadPagesSayClosed()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await PhoneSetupFlows.PairedAsync(host);
        var (misreadId, misread, _) = await PhoneSetupFlows.PairedAsync(host);
        await using (var context = host.Contexts.For(misreadId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, RandomNumberGenerator.GetBytes(64)));
        }

        using var stranger = host.NewBrowser();
        var reader = await browser.OpenAsync("/data");
        var leftover = await misread.OpenAsync("/data");
        var signedOut = await stranger.OpenAsync("/signin");

        Assert.Contains(Reader, reader.Html, StringComparison.Ordinal);
        Assert.DoesNotContain(Closed, reader.Html, StringComparison.Ordinal);
        Assert.Contains("src=\"/js/lock.js\"", reader.Html, StringComparison.Ordinal);
        Assert.All([leftover, signedOut], page =>
        {
            Assert.Contains(Closed, page.Html, StringComparison.Ordinal);
            Assert.DoesNotContain(Reader, page.Html, StringComparison.Ordinal);
            Assert.Contains("src=\"/js/lock.js\"", page.Html, StringComparison.Ordinal);
            MarkupAssert.NothingInline(page.Html);
        });
    }
}
