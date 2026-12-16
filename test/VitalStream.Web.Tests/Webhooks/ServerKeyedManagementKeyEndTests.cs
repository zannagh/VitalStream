// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>The end of a management key on an account whose server holds the keys: its hooks hold server wraps, and a leak rotates groups. They go with the server-keyed core.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedManagementKeyEndTests
{
    [PostgresFact]
    public async Task RevokedAsLeaked_ItsHooksEnd_AndGetNoNewKey()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (made, _) = await HookAsync(agent, "activity");
        var (mine, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        var (taken, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{taken}/rotate", await ReissueAsync(agent, ["activity"]))).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(stage.Browser, keyId, "leaked")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.SendAsync(HttpMethod.Get, ApiPath)).StatusCode);
        foreach (var ended in new[] { made, taken })
        {
            var (_, credential) = await WebhookFlows.RowsAsync(stage.Host, stage.UserId, ended);
            Assert.NotNull(credential.RevokedAt);
            Assert.Empty(await CredentialFlows.WrapsAsync(stage.Host, stage.UserId, credential.Id));
            Assert.False(await WebhookFlows.MayDeliverAsync(stage.Host, stage.UserId, ended));
        }

        Assert.True(await WebhookFlows.MayDeliverAsync(stage.Host, stage.UserId, mine));
        await using var context = stage.Host.Contexts.For(stage.UserId);
        Assert.Equal(2, await context.GroupKeys.Where(g => g.Group == TypeGroup.Activity).MaxAsync(g => g.GroupEpoch));
    }

    [PostgresFact]
    public async Task ExpiryOrRoutineRevocation_LeavesItsHooks()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (id, _) = await HookAsync(agent, "activity");

        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(stage.Browser, keyId)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.SendAsync(HttpMethod.Get, ApiPath)).StatusCode);
        Assert.True(await WebhookFlows.MayDeliverAsync(stage.Host, stage.UserId, id));
    }

    [PostgresFact]
    public async Task AKeyRevokedWhileItMakesAHook_MakesNone()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var body = JsonSerializer.SerializeToElement(await BodyAsync(agent, "activity"), JsonSerializerOptions.Web);
        var manager = await CredentialFlows.RowAsync(stage.Host, stage.UserId, keyId);
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var source = new AgentKeySource(manager, body.GetProperty("credentialId").GetGuid(), body.GetProperty("wraps").Deserialize<List<AgentWrap>>(JsonSerializerOptions.Web)!);
        await CredentialFlows.RevokeAsync(stage.Browser, keyId, "leaked");

        await using var scope = stage.Host.Factory.Services.CreateAsyncScope();
        var (outcome, issued) = await scope.ServiceProvider.GetRequiredService<WebhookIssuer>()
            .IssueAsync(stage.UserId, source, new WebhookSpec("late", WebhookFlows.Url, ReceiverKey.Shared.PublicBytes, [TypeGroup.Activity], null), null, CancellationToken.None);

        Assert.NotEqual(WebhookOutcome.Done, outcome);
        Assert.Null(issued);
        Assert.False(await context.Webhooks.AnyAsync());
    }
}
