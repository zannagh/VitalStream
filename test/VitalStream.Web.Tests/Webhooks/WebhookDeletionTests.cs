// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Deleting a webhook ends every key of it, whichever row is hidden or pointed elsewhere, or says that it did not.</summary>
[Trait("Db", "Postgres")]
public sealed class WebhookDeletionTests
{
    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PointedAtAnOlderKey_TheLiveKeyEndsToo(bool wholeOldRow)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, "sleep");
        var (before, _) = await RowsAsync(host, userId, id);
        await RotatedAsync(browser, id);
        var (webhook, live) = await RowsAsync(host, userId, id);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Webhooks.ExecuteUpdateAsync(u => u
                .SetProperty(h => h.CredentialId, before.CredentialId)
                .SetProperty(h => h.SealedSigningKey, wholeOldRow ? before.SealedSigningKey : webhook.SealedSigningKey)
                .SetProperty(h => h.RowMac, wholeOldRow ? before.RowMac : webhook.RowMac));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, id, "leaked")).StatusCode);

        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.True(anchors.IsCredentialRevoked(userId, live.Id));
        Assert.Empty(await CredentialFlows.WrapsAsync(host, userId, live.Id));
    }

    [PostgresFact]
    public async Task AHiddenLiveKey_PutBackAfterTheDeletion_GetsNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, "sleep");
        var (before, _) = await RowsAsync(host, userId, id);
        await RotatedAsync(browser, id);
        var (webhook, live) = await RowsAsync(host, userId, id);
        var copy = await RestoredRows.CopyAsync(host, userId, live.Id);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Webhooks.ExecuteUpdateAsync(u => u.SetProperty(h => h.CredentialId, before.CredentialId));
            await context.Notices.Where(n => n.CredentialId == live.Id).ExecuteDeleteAsync();
            await context.KeyWraps.Where(w => w.CredentialId == live.Id).ExecuteDeleteAsync();
            await context.ApiCredentials.Where(c => c.Id == live.Id).ExecuteDeleteAsync();
        }

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, id, "leaked")).StatusCode);
        await copy.PutBackAsync(host);
        await using (var context = host.Contexts.For(userId))
        {
            context.Webhooks.Add(webhook);
            await context.SaveChangesAsync();
        }

        await AccountSetupFlows.RotateGroupAsync(host, userId, browser, TypeGroup.Sleep);
        Assert.DoesNotContain(await CredentialFlows.WrapsAsync(host, userId, live.Id), w => w.GroupEpoch > 1);
        Assert.False(await MayDeliverAsync(host, userId, id));
        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync($"/account/webhooks/{id}/rotate", new { })).StatusCode);
    }

    [PostgresFact]
    public async Task AnOlderKeyAndItsHookPutBack_DeletedAsLeaked_ChangesEveryGroup()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, "sleep");
        var (oldHook, oldKey) = await RowsAsync(host, userId, id);
        var old = await RestoredRows.CopyAsync(host, userId, oldKey.Id);
        await RotatedAsync(browser, id);
        var (_, live) = await RowsAsync(host, userId, id);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Webhooks.ExecuteDeleteAsync();
            await context.Notices.Where(n => n.CredentialId == live.Id).ExecuteDeleteAsync();
            await context.KeyWraps.Where(w => w.CredentialId == live.Id).ExecuteDeleteAsync();
            await context.ApiCredentials.Where(c => c.Id == live.Id).ExecuteDeleteAsync();
        }

        await old.PutBackAsync(host);
        await using (var context = host.Contexts.For(userId))
        {
            context.Webhooks.Add(oldHook);
            await context.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, id, "leaked")).StatusCode);

        // The hidden key may have had any group.
        await using var after = host.Contexts.For(userId);
        var newest = await after.GroupKeys.GroupBy(g => g.Group).Select(g => g.Max(k => k.GroupEpoch)).ToListAsync();
        Assert.All(newest, epoch => Assert.Equal(2, epoch));
    }

    /// <summary>An earlier key of it, whose rows may be hidden, may have had any group.</summary>
    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnUntouchedHook_LeakedChangesEveryGroup(bool byItsKey)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, secret) = await CreatedAsync(browser, "sleep");

        using var answer = byItsKey ? await CredentialFlows.RevokeAsync(browser, CredentialId(secret), "leaked") : await DeleteAsync(browser, id, "leaked");

        Assert.Equal(HttpStatusCode.NoContent, answer.StatusCode);
        await using var after = host.Contexts.For(userId);
        var newest = await after.GroupKeys.GroupBy(g => g.Group).Select(g => g.Max(k => k.GroupEpoch)).ToListAsync();
        Assert.All(newest, epoch => Assert.Equal(2, epoch));
    }

    [PostgresTheory]
    [InlineData("leaked")]
    [InlineData("routine")]
    public async Task ARowUnderAMadeUpId_IsNoSuccess(string reason)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, "sleep");
        var (_, live) = await RowsAsync(host, userId, id);
        var made = Guid.NewGuid();
        await using (var context = host.Contexts.For(userId))
        {
            await context.Webhooks.Where(h => h.Id == id).ExecuteUpdateAsync(u => u.SetProperty(h => h.Id, made));
        }

        Assert.Equal(HttpStatusCode.Conflict, (await DeleteAsync(browser, made, reason)).StatusCode);

        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.True(anchors.IsCredentialRevoked(userId, live.Id) && anchors.IsWebhookDeleted(userId, id));

        // Nothing can ever be learned about it, so the row goes: it must not stay listed and use up a place.
        Assert.Empty((await ListedAsync(browser)).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(browser, made, reason)).StatusCode);
        await using var after = host.Contexts.For(userId);
        Assert.Equal(1, await after.Notices.CountAsync(n => n.Kind == NoticeKind.WebhookDeletionUnclear));
    }

    [PostgresFact]
    public async Task ARoutineDeletion_KeepsTheOwnersPause()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, "sleep");
        await browser.PostAsync($"/account/webhooks/{id}/pause", new { });

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, id)).StatusCode);

        Assert.True(host.Factory.Services.GetRequiredService<ManifestAnchors>().IsWebhookPaused(userId, id));
    }

    [PostgresFact]
    public async Task WhileTheAnchorIsLost_NoHookIsMadeRolledOrResumed()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, "sleep");
        host.Factory.Services.GetRequiredService<ManifestAnchors>().MarkLost();

        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync("/account/webhooks", Body("sleep"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync($"/account/webhooks/{id}/rotate", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync($"/account/webhooks/{id}/resume", new { })).StatusCode);

        await using var context = host.Contexts.For(userId);
        Assert.Equal(1, await context.ApiCredentials.CountAsync());
    }
}
