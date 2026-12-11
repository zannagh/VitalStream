// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;

namespace VitalStream.Web.Tests.Ui;

[Trait("Db", "Postgres")]
public sealed class ManagementKeysPageTests
{
    private const string Path = "/webhooks/keys";

    [PostgresFact]
    public async Task AKey_IsMadeShownOnceAndRevoked()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase) = await CredentialFlows.UnlockedAccountAsync(host);
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Contains("from the last 10 minutes", (await CreateAsync(browser, "sleep")).Text, StringComparison.Ordinal);
        browser = await IdentityFlows.SignedInAsync(host, userId);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);

        Assert.Contains("Confirm that its webhooks may send", (await CreateAsync(browser, "symptoms")).Text, StringComparison.Ordinal);
        var made = await CreateAsync(browser, "sleep");
        var key = PageForms.Secret(made.Html);

        Assert.Matches("^vsm_[0-9a-f]{32}_[A-Za-z0-9_-]{43}$", key);
        MarkupAssert.NothingInline(made.Html);
        var later = await browser.OpenAsync(Path);
        Assert.DoesNotContain(key, later.Html, StringComparison.Ordinal);
        Assert.Contains("active", later.Text, StringComparison.Ordinal);

        var id = Guid.ParseExact(key.AsSpan(4, 32), "N");
        await browser.SubmitAsync(Path + "?revoke=" + id, "revoke", ("Key", id.ToString()), ("Reason", "routine"));
        Assert.Contains("revoked", (await browser.OpenAsync(Path)).Text, StringComparison.Ordinal);
    }

    private static async Task<PageResult> CreateAsync(Browser browser, string group)
    {
        var page = await browser.OpenAsync(Path);
        return await browser.SubmitAsync(
            Path, "create", ("Name", "Agent"), ("Manage", "yes"), ("Groups", group), ("Hours", "24"), ("PublicKey", ReceiverKey.PublicText), ("Nonce", PageForms.Hidden(page.Html, "Nonce")));
    }
}
