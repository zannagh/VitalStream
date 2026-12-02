// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

[Trait("Db", "Postgres")]
public sealed class WebhookExpiryTests
{
    [PostgresFact]
    public async Task AWebhook_DoesNotExpire_UnlessAskedTo()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (forever, _) = await CreatedAsync(stage.Browser, "activity");
        var limited = await stage.Browser.PostAsync("/account/webhooks", new { name = "limited", url = Url, groups = new[] { "activity" }, expiresInDays = 30 });
        Assert.Equal(HttpStatusCode.OK, limited.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await stage.Browser.PostAsync("/account/webhooks", new { name = "x", url = Url, groups = new[] { "activity" }, expiresInDays = 0 })).StatusCode);

        stage.Host.Clock.Advance(TimeSpan.FromDays(31));
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var ids = await context.Webhooks.Select(h => h.Id).ToListAsync();

        Assert.True(await MayDeliverAsync(stage.Host, stage.UserId, forever));
        Assert.False(await MayDeliverAsync(stage.Host, stage.UserId, ids.Single(i => i != forever)));
    }

    [PostgresFact]
    public async Task ADeletedWebhook_StaysRefused_ForGood()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, "sleep");
        var (webhook, credential) = await RowsAsync(host, userId, id);
        await DeleteAsync(browser, id);

        // Another revocation far later drops entries past their expiry; this one has none.
        host.Clock.Advance(TimeSpan.FromDays(5000));
        var anchors = (VitalStream.Authentication.Keys.ManifestAnchors)host.Factory.Services.GetService(typeof(VitalStream.Authentication.Keys.ManifestAnchors))!;
        anchors.RevokeCredential(userId, Guid.NewGuid(), WebhookPolicy.NoExpiry, host.Clock.Now);

        Assert.True(anchors.IsCredentialRevoked(userId, credential.Id));
        Assert.False(((WebhookGate)host.Factory.Services.GetService(typeof(WebhookGate))!).Allows(webhook, credential, credential.KeyEpoch));
    }

    [PostgresFact]
    public async Task NothingDeliveredFor90Days_RaisesOneNotice_AndASuccessStartsAgain()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        stage.Host.Clock.Advance(WebhookPolicy.IdleNotice + TimeSpan.FromHours(2));
        await stage.RunAsync();
        stage.Host.Clock.Advance(TimeSpan.FromDays(1));
        await stage.RunAsync();

        Assert.Equal(1, await IdleNoticesAsync(stage));
        Assert.True(await MayDeliverAsync(stage.Host, stage.UserId, id));

        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.Webhooks.ExecuteUpdateAsync(u => u.SetProperty(h => h.LastSuccessAt, stage.Host.Clock.Now));
        }

        stage.Host.Clock.Advance(TimeSpan.FromDays(89));
        await stage.RunAsync();
        Assert.Equal(1, await IdleNoticesAsync(stage));
        stage.Host.Clock.Advance(TimeSpan.FromDays(2));
        await stage.RunAsync();
        Assert.Equal(2, await IdleNoticesAsync(stage));
    }

    private static async Task<int> IdleNoticesAsync(WebhookStage stage)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        return await context.Notices.CountAsync(n => n.Kind == NoticeKind.WebhookIdle);
    }
}
