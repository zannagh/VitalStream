// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>How a management key ends, what happens to its webhooks, and that its rows cannot be forged.</summary>
[Trait("Db", "Postgres")]
public sealed class ManagementKeyEndTests
{
    [PostgresFact]
    public async Task RevokedAsLeaked_ItsHooksEnd_AndGetNoNewKey()
    {
        await using var stage = await WebhookStage.StartAsync();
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
        await using var stage = await WebhookStage.StartAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (id, _) = await HookAsync(agent, "activity");

        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(stage.Browser, keyId)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.SendAsync(HttpMethod.Get, ApiPath)).StatusCode);
        Assert.True(await WebhookFlows.MayDeliverAsync(stage.Host, stage.UserId, id));
    }

    [PostgresFact]
    public async Task AFullRotation_StopsTheKey()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (keyId, key) = await KeyAsync(browser, ["sleep"]);
        var code = await KeyRotationTests.StartAsync(browser, "/account/keys/rotate", new { passphrase = KeyLifecycleTests.NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/keys/confirm", new { lastGroup = AccountSetupFlows.LastGroup(code) })).StatusCode);

        using var agent = new SyntheticConsumer(host, key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.SendAsync(HttpMethod.Get, ApiPath)).StatusCode);
        Assert.Empty(await CredentialFlows.WrapsAsync(host, userId, keyId));
    }

    [PostgresFact]
    public async Task RevokedRows_PutBackFromABackup_AreRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (keyId, key) = await KeyAsync(browser, ["sleep"]);
        var backup = await CredentialFlows.RowAsync(host, userId, keyId);
        await CredentialFlows.RevokeAsync(browser, keyId);
        await using (var context = host.Contexts.For(userId))
        {
            await context.ApiCredentials.Where(c => c.Id == keyId).ExecuteUpdateAsync(u => u
                .SetProperty(c => c.RevokedAt, (DateTimeOffset?)null)
                .SetProperty(c => c.RowMac, backup.RowMac));
        }

        using var agent = new SyntheticConsumer(host, key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.SendAsync(HttpMethod.Get, ApiPath)).StatusCode);
    }

    [PostgresFact]
    public async Task AChangedPublicKeyOrIssuer_FailsTheTag()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (id, _) = await HookAsync(agent, "activity");
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.ApiCredentials.Where(c => c.IssuedBy != null).ExecuteUpdateAsync(u => u.SetProperty(c => c.IssuedBy, (Guid?)null));
            await context.ApiCredentials.Where(c => c.Id == keyId).ExecuteUpdateAsync(u => u.SetProperty(c => c.PublicKey, new ReceiverKey().PublicBytes));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.SendAsync(HttpMethod.Get, ApiPath)).StatusCode);
        Assert.Equal("tampered", await WebhookFlows.StateAsync(stage.Browser, id));
    }

    [PostgresFact]
    public async Task AKeyRevokedWhileItMakesAHook_MakesNone()
    {
        await using var stage = await WebhookStage.StartAsync();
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
