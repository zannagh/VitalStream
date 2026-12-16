// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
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
}
