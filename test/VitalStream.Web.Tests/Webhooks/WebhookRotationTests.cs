// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>A new secret and the end of the old one are one step, also outside Postgres.</summary>
[Trait("Db", "Postgres")]
public sealed class WebhookRotationTests
{
    [PostgresFact]
    public async Task TheOldSecret_IsAnchoredForGood_WithTheNewOne()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, old) = await CreatedAsync(browser, "sleep");

        await RotatedAsync(browser, id);

        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.True(anchors.IsCredentialRevoked(userId, CredentialId(old)));
        host.Clock.Advance(TimeSpan.FromDays(5000));
        anchors.RevokeCredential(userId, Guid.NewGuid(), WebhookPolicy.NoExpiry, host.Clock.Now);
        Assert.True(anchors.IsCredentialRevoked(userId, CredentialId(old)));
    }

    [PostgresFact]
    public async Task IfTheAnchorCannotBeWritten_NothingChanges()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, old) = await CreatedAsync(browser, "sleep");
        File.Delete(host.AnchorFile);
        Directory.CreateDirectory(host.AnchorFile);

        Assert.NotEqual(HttpStatusCode.OK, (await browser.PostAsync($"/account/webhooks/{id}/rotate", new { })).StatusCode);

        var (webhook, credential) = await RowsAsync(host, userId, id);
        Assert.Equal(CredentialId(old), webhook.CredentialId);
        Assert.Null(credential.RevokedAt);
        Assert.Single(await OpenedAsync(host, userId, id));
    }

    [PostgresFact]
    public async Task AHookRevokedMeanwhile_GetsNoNewSecret()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, old) = await CreatedAsync(browser, "sleep");

        // The database was put back, but the anchor remembers the revocation.
        host.Factory.Services.GetRequiredService<ManifestAnchors>().RevokeCredential(userId, CredentialId(old), WebhookPolicy.NoExpiry, host.Clock.Now);

        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync($"/account/webhooks/{id}/rotate", new { })).StatusCode);
        Assert.Equal(CredentialId(old), (await RowsAsync(host, userId, id)).Webhook.CredentialId);
        Assert.False(await MayDeliverAsync(host, userId, id));
    }

    [PostgresFact]
    public async Task AWebhook_DoesNotExpire_UnlessAskedTo()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (forever, _) = await CreatedAsync(browser, "sleep");
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync("/account/webhooks", new { name = "limited", url = Url, publicKey = ReceiverKey.PublicText, groups = new[] { "sleep" }, expiresInDays = 30 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/webhooks", new { name = "x", url = Url, publicKey = ReceiverKey.PublicText, groups = new[] { "sleep" }, expiresInDays = 0 })).StatusCode);
        await using var context = host.Contexts.For(userId);
        var limited = await context.Webhooks.Where(h => h.Id != forever).Select(h => h.Id).SingleAsync();

        host.Clock.Advance(TimeSpan.FromDays(31));

        Assert.True(await MayDeliverAsync(host, userId, forever));
        Assert.False(await MayDeliverAsync(host, userId, limited));
    }
}
