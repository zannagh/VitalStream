// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Ui;

/// <summary>What <c>js/lock.js</c> reads to tell other tabs: every page says whether the data is open.</summary>
[Trait("Db", "Postgres")]
public sealed class LockSignalTests
{
    private const string Open = "data-lock=\"open\"";

    private const string Closed = "data-lock=\"closed\"";

    [PostgresFact]
    public async Task APageSaysWhetherTheDataIsOpen_AndTheOneAfterALockSaysClosed()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await PairedAsync(host);
        using var stranger = host.NewBrowser();
        var open = await browser.OpenAsync("/data");

        AccountSetupFlows.Lock(host, userId);
        var locked = await browser.OpenAsync("/data");
        var signedOut = await stranger.OpenAsync("/signin");

        Assert.Contains(Open, open.Html, StringComparison.Ordinal);
        Assert.All([locked, signedOut], page =>
        {
            Assert.Contains(Closed, page.Html, StringComparison.Ordinal);
            Assert.DoesNotContain(Open, page.Html, StringComparison.Ordinal);
            Assert.Contains("src=\"/js/lock.js\"", page.Html, StringComparison.Ordinal);
            MarkupAssert.NothingInline(page.Html);
        });
    }
}
