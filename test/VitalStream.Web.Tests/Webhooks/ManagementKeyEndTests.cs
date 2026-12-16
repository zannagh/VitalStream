// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>How a management key ends, what happens to its webhooks, and that its rows cannot be forged.</summary>
[Trait("Db", "Postgres")]
public sealed class ManagementKeyEndTests
{
    [PostgresFact]
    public async Task RevokedRows_PutBackFromABackup_AreRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await CredentialFlows.AccountAsync(host);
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
    public async Task ARoutineRevocation_LeavesItsHooks_WhichStillDeliver()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (id, secret) = await HookAsync(agent, "activity");
        await stage.GrantAsync(WebhookFlows.CredentialId(secret), ["activity"]);

        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(stage.Browser, keyId)).StatusCode);
        await stage.UploadAsync(1);
        await stage.RunAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.SendAsync(HttpMethod.Get, ApiPath)).StatusCode);
        Assert.True(await WebhookFlows.MayDeliverAsync(stage.Host, stage.UserId, id));
        var records = Assert.Single(stage.Sender.Messages, m => m.Event == "records");
        Assert.Equal(id, stage.Body(stage.Sender.Messages.IndexOf(records)).GetProperty("webhookId").GetGuid());
    }

    [PostgresFact]
    public async Task AKeyRevokedWhileItMakesAHook_MakesNone()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (keyId, _) = await KeyAsync(stage.Browser, ["activity"]);
        var spec = new WebhookSpec("late", WebhookFlows.Url, ReceiverKey.Shared.PublicBytes, [TypeGroup.Activity], null);

        // Control: the same call, made as a phone-keyed account's management key makes it, makes the hook while the key stands.
        await using var scope = stage.Host.Factory.Services.CreateAsyncScope();
        var issuer = scope.ServiceProvider.GetRequiredService<WebhookIssuer>();
        var (control, made) = await issuer.IssueAsync(stage.UserId, new PhoneApprovalKeySource(keyId), spec, null, CancellationToken.None);
        Assert.Equal(WebhookOutcome.Done, control);
        Assert.NotNull(made);

        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(stage.Browser, keyId)).StatusCode);
        var (outcome, issued) = await issuer.IssueAsync(stage.UserId, new PhoneApprovalKeySource(keyId), spec, null, CancellationToken.None);

        // Refused for the revoked key itself, not for a key change.
        Assert.Equal(WebhookOutcome.NoKeys, outcome);
        Assert.Null(issued);
        await using var context = stage.Host.Contexts.For(stage.UserId);
        Assert.Equal(1, await context.Webhooks.CountAsync());
    }
}
