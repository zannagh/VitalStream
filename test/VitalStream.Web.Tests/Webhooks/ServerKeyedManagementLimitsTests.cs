// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>What a leaked management key cannot hold on to, and what it may not undo.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedManagementLimitsTests
{
    [PostgresFact]
    public async Task ARevokedManagementKey_PutBackWithAPlantedWrap_GetsNoNewKey()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, _) = await KeyAsync(browser, ["sleep"]);
        var copy = await RestoredRows.CopyAsync(host, userId, id);
        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(browser, id, "leaked")).StatusCode);

        await copy.PutBackAsync(host, 2);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/sleep/rotate")).StatusCode);

        Assert.DoesNotContain(3, (await CredentialFlows.WrapsAsync(host, userId, id)).Select(w => w.GroupEpoch!.Value));
    }

    [PostgresFact]
    public async Task APublicKeyAManagementKeySet_StaysItsOwn_WhenTheOwnerRollsTheSecret()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        foreach (var repeated in new[] { false, true })
        {
            var (hook, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
            var theirs = new ReceiverKey();
            await SetKeyAsync(agent, hook, theirs);

            // The owner leaves the field blank, or pastes back the key the list shows.
            (await stage.Browser.PostAsync($"/account/webhooks/{hook}/rotate", new { publicKey = repeated ? theirs.Text : null })).EnsureSuccessStatusCode();
        }

        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(stage.Browser, keyId, "leaked")).StatusCode);

        foreach (var hook in (await WebhookFlows.ListedAsync(stage.Browser)).EnumerateArray().Select(h => h.GetProperty("id").GetGuid()))
        {
            Assert.False(await WebhookFlows.MayDeliverAsync(stage.Host, stage.UserId, hook));
            Assert.Empty(await CredentialFlows.WrapsAsync(stage.Host, stage.UserId, (await WebhookFlows.RowsAsync(stage.Host, stage.UserId, hook)).Credential.Id));
        }
    }

    [PostgresFact]
    public async Task AKeyTheOwnerSets_EndsThat_AndTheOwnersOwnKeyNeverWasTheirs()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (replaced, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        await SetKeyAsync(agent, replaced, new ReceiverKey());
        (await stage.Browser.PostAsync($"/account/webhooks/{replaced}/rotate", new { publicKey = new ReceiverKey().Text })).EnsureSuccessStatusCode();
        var (same, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        await SetKeyAsync(agent, same, ReceiverKey.Shared);
        (await stage.Browser.PostAsync($"/account/webhooks/{same}/rotate", new { })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(stage.Browser, keyId, "leaked")).StatusCode);

        Assert.True(await WebhookFlows.MayDeliverAsync(stage.Host, stage.UserId, replaced));
        Assert.True(await WebhookFlows.MayDeliverAsync(stage.Host, stage.UserId, same));
    }

    [PostgresFact]
    public async Task AWebhookHiddenDuringTheLeakedRevoke_GetsNothing_WhenItsRowsComeBack()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (hook, _) = await HookAsync(agent, "activity");
        (await stage.Browser.PostAsync($"/account/webhooks/{hook}/rotate", new { })).EnsureSuccessStatusCode();
        var (webhook, credential) = await WebhookFlows.RowsAsync(stage.Host, stage.UserId, hook);
        var copy = await RestoredRows.CopyAsync(stage.Host, stage.UserId, credential.Id);
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.Webhooks.ExecuteDeleteAsync();
            await context.Notices.Where(n => n.CredentialId == credential.Id).ExecuteUpdateAsync(u => u.SetProperty(n => n.CredentialId, (Guid?)null));
            await context.KeyWraps.Where(w => w.CredentialId == credential.Id).ExecuteDeleteAsync();
            await context.ApiCredentials.Where(c => c.Id == credential.Id).ExecuteDeleteAsync();
        }

        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(stage.Browser, keyId, "leaked")).StatusCode);
        await copy.PutBackAsync(stage.Host, 2);
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            context.Webhooks.Add(webhook);
            await context.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.NoContent, (await stage.Browser.PostAsync("/account/groups/activity/rotate")).StatusCode);
        Assert.DoesNotContain(3, (await CredentialFlows.WrapsAsync(stage.Host, stage.UserId, credential.Id)).Select(w => w.GroupEpoch!.Value));
        Assert.False(await WebhookFlows.MayDeliverAsync(stage.Host, stage.UserId, hook));
    }

    [PostgresFact]
    public async Task AChangedCreatorInTheDatabase_HidesNothingFromTheLeakedRevoke()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (hook, _) = await HookAsync(agent, "activity");
        (await stage.Browser.PostAsync($"/account/webhooks/{hook}/rotate", new { })).EnsureSuccessStatusCode();
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.Webhooks.ExecuteUpdateAsync(u => u.SetProperty(h => h.CreatedBy, (Guid?)null));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(stage.Browser, keyId, "leaked")).StatusCode);

        var (_, credential) = await WebhookFlows.RowsAsync(stage.Host, stage.UserId, hook);
        Assert.NotNull(credential.RevokedAt);
        Assert.Empty(await CredentialFlows.WrapsAsync(stage.Host, stage.UserId, credential.Id));
    }

    [PostgresFact]
    public async Task OnlyTheOwner_UndoesTheOwnersPause()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (_, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (id, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        Task<(HttpStatusCode Status, System.Text.Json.JsonElement Body)> Ask(string action) => SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{id}/{action}");

        // Its own pause it may undo; not one the owner made too.
        Assert.Equal(HttpStatusCode.NoContent, (await Ask("pause")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await Ask("resume")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await Ask("pause")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Browser.PostAsync($"/account/webhooks/{id}/pause", new { })).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await Ask("resume")).Status);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{id}/rotate", await ReissueAsync(agent, ["activity"]))).Status);
        Assert.Equal("paused", await WebhookFlows.StateAsync(stage.Browser, id));
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Browser.PostAsync($"/account/webhooks/{id}/resume", new { })).StatusCode);
        Assert.Equal("active", await WebhookFlows.StateAsync(stage.Browser, id));
    }

    [PostgresFact]
    public async Task AKeyThatOnlyReadsLogs_HoldsNoGroupKeys_AlsoAfterAKeyChange_AndItsLeakChangesEveryGroup()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (hook, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        var (id, key) = await KeyAsync(stage.Browser, ["activity"], manage: false);
        using var reader = new SyntheticConsumer(stage.Host, key);
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Browser.PostAsync("/account/groups/activity/rotate")).StatusCode);

        Assert.Empty(await CredentialFlows.WrapsAsync(stage.Host, stage.UserId, id));
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(reader, HttpMethod.Get, $"{ApiPath}/{hook}/deliveries")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(stage.Browser, id, "leaked")).StatusCode);
        await using var context = stage.Host.Contexts.For(stage.UserId);
        Assert.Equal(3, await context.GroupKeys.Where(g => g.Group == TypeGroup.Activity).MaxAsync(g => g.GroupEpoch));
        Assert.Equal(2, await context.GroupKeys.Where(g => g.Group == TypeGroup.Vitals).MaxAsync(g => g.GroupEpoch));
    }

    private static async Task SetKeyAsync(SyntheticConsumer agent, Guid hook, ReceiverKey receiver)
    {
        var (credentialId, wraps) = await SealAsync(agent, receiver, "activity");
        var body = new { publicKey = receiver.Text, credentialId, wraps };
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{hook}/rotate", body)).Status);
    }
}
