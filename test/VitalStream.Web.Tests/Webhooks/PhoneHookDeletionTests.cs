// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>
/// Deleting a phone-keyed hook whose row a database writer pointed at a key that is not its own, or moved to an id nobody
/// made. A routine deletion spares a key this server made for something that is still there; a key of a hook that is gone
/// ends with it; without a key of its own the deletion is no success.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneHookDeletionTests
{
    [PostgresFact]
    public async Task AnotherHooksKey_IsSpared_ByARoutineDeletion()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (mine, _) = await stage.CreatedAsync("sleep");
        var (other, live) = await FreedKeyAsync(stage);
        await PointAsync(stage, mine, live);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(stage.Browser, mine)).StatusCode);

        Assert.False(Anchors(stage).IsWebhookDeleted(stage.UserId, other));
        Assert.False(Anchors(stage).IsCredentialRevoked(stage.UserId, live));
        await PointAsync(stage, other, live);
        Assert.True(await MayDeliverAsync(stage.Host, stage.UserId, other));
    }

    [PostgresFact]
    public async Task AKeyOfAHookThatIsGone_EndsWithIt()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (mine, _) = await stage.CreatedAsync("sleep");
        var (gone, secret) = await stage.CreatedAsync("activity");
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            Assert.Equal(1, await context.Webhooks.Where(h => h.Id == gone).ExecuteDeleteAsync());
        }

        await PointAsync(stage, mine, CredentialId(secret));

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(stage.Browser, mine)).StatusCode);
        Assert.True(Anchors(stage).IsWebhookDeleted(stage.UserId, gone) && Anchors(stage).IsCredentialRevoked(stage.UserId, CredentialId(secret)));
    }

    [PostgresFact]
    public async Task AnApiKey_IsSpared_ByARoutineDeletion()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (mine, _) = await stage.CreatedAsync("sleep");
        var (api, credential) = await ApiKeyAsync(stage);
        await PointAsync(stage, mine, api);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(stage.Browser, mine)).StatusCode);

        Assert.Equal(CredentialAuthOutcome.Accepted, await CredentialFlows.AuthenticateAsync(stage.Host, credential));
    }

    [PostgresFact]
    public async Task AnApiKey_ShownByAHookWithNoKeyOfItsOwn_Ends_AndTheDeletionIsNoSuccess()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (mine, secret) = await stage.CreatedAsync("sleep");
        var (api, credential) = await ApiKeyAsync(stage);
        await PointAsync(stage, mine, api);
        await HideKeyAsync(stage, CredentialId(secret));

        Assert.Equal(HttpStatusCode.Conflict, (await DeleteAsync(stage.Browser, mine)).StatusCode);

        Assert.Equal(CredentialAuthOutcome.Refused, await CredentialFlows.AuthenticateAsync(stage.Host, credential));
        Assert.Equal(1, await UnclearNoticesAsync(stage));
    }

    [PostgresFact]
    public async Task WithNoKeyOfItsOwn_TheShownKeyEnds_AndTheDeletionIsNoSuccess()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (mine, secret) = await stage.CreatedAsync("sleep");
        var (other, live) = await FreedKeyAsync(stage);
        await PointAsync(stage, mine, live);
        await HideKeyAsync(stage, CredentialId(secret));

        Assert.Equal(HttpStatusCode.Conflict, (await DeleteAsync(stage.Browser, mine)).StatusCode);

        Assert.True(Anchors(stage).IsWebhookDeleted(stage.UserId, other) && Anchors(stage).IsCredentialRevoked(stage.UserId, live));
        Assert.DoesNotContain((await ListedAsync(stage.Browser)).EnumerateArray(), h => h.GetProperty("id").GetGuid() == mine);
        Assert.Equal(1, await UnclearNoticesAsync(stage));
    }

    [PostgresFact]
    public async Task ARowUnderAMadeUpId_IsNoSuccess_AndGoes()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, secret) = await stage.CreatedAsync("sleep");
        var made = Guid.NewGuid();
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            Assert.Equal(1, await context.Webhooks.Where(h => h.Id == id).ExecuteUpdateAsync(u => u.SetProperty(h => h.Id, made)));
        }

        Assert.Equal(HttpStatusCode.Conflict, (await DeleteAsync(stage.Browser, made)).StatusCode);

        Assert.True(Anchors(stage).IsCredentialRevoked(stage.UserId, CredentialId(secret)) && Anchors(stage).IsWebhookDeleted(stage.UserId, id));

        // Nothing can ever be learned about it, so the row goes: it must not stay listed and use up a place.
        Assert.Empty((await ListedAsync(stage.Browser)).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(stage.Browser, made)).StatusCode);
        Assert.Equal(1, await UnclearNoticesAsync(stage));
    }

    [PostgresFact]
    public async Task ARoutineDeletion_KeepsTheOwnersPause()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await stage.CreatedAsync("sleep");
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Browser.PostAsync($"/account/webhooks/{id}/pause", new { })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(stage.Browser, id)).StatusCode);

        Assert.True(Anchors(stage).IsWebhookPaused(stage.UserId, id));
    }

    [PostgresFact]
    public async Task WhileTheAnchorIsLost_NoHookIsMade()
    {
        await using var stage = await WebhookStage.StartAsync();
        await stage.CreatedAsync("sleep");
        Anchors(stage).MarkLost();

        Assert.Equal(HttpStatusCode.Conflict, (await stage.Browser.PostAsync("/account/webhooks", Body("sleep"))).StatusCode);

        await using var context = stage.Host.Contexts.For(stage.UserId);
        Assert.Equal(1, await context.Webhooks.CountAsync());
    }

    // Another hook that stays, whose row points at a third hook's key (that hook's row is gone), so that its own key is
    // free to point another row at: a key holds one hook.
    private static async Task<(Guid Hook, Guid LiveKey)> FreedKeyAsync(WebhookStage stage)
    {
        var (hook, secret) = await stage.CreatedAsync("activity");
        var (third, thirdSecret) = await stage.CreatedAsync("activity");
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            Assert.Equal(1, await context.Webhooks.Where(h => h.Id == third).ExecuteDeleteAsync());
        }

        await PointAsync(stage, hook, CredentialId(thirdSecret));
        return (hook, CredentialId(secret));
    }

    private static async Task<(Guid Id, string Credential)> ApiKeyAsync(WebhookStage stage)
    {
        var (id, credential) = await CredentialFlows.CreatedAsync(stage.Browser, CredentialFlows.Body(read: ["sleep"]));
        await stage.GrantAsync(id, ["sleep"], days: 30);
        Assert.Equal(CredentialAuthOutcome.Accepted, await CredentialFlows.AuthenticateAsync(stage.Host, credential));
        return (id, credential);
    }

    private static async Task HideKeyAsync(WebhookStage stage, Guid credential)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var grants = await context.CredentialGrants.Where(g => g.CredentialId == credential).Select(g => g.Id).ToListAsync();
        await context.Notices.Where(n => n.CredentialId == credential).ExecuteDeleteAsync();
        await context.CredentialGrantWraps.Where(w => grants.Contains(w.GrantId)).ExecuteDeleteAsync();
        await context.CredentialGrants.Where(g => g.CredentialId == credential).ExecuteDeleteAsync();
        Assert.Equal(1, await context.ApiCredentials.Where(c => c.Id == credential).ExecuteDeleteAsync());
    }

    private static async Task<int> UnclearNoticesAsync(WebhookStage stage)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        return await context.Notices.CountAsync(n => n.Kind == NoticeKind.WebhookDeletionUnclear);
    }

    private static ManifestAnchors Anchors(WebhookStage stage) => stage.Host.Factory.Services.GetRequiredService<ManifestAnchors>();

    private static async Task PointAsync(WebhookStage stage, Guid hook, Guid credential)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        Assert.Equal(1, await context.Webhooks.Where(h => h.Id == hook).ExecuteUpdateAsync(u => u.SetProperty(h => h.CredentialId, credential)));
    }
}
