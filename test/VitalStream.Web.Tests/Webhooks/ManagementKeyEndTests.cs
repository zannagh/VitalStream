// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Wraps;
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
        await SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{taken}/rotate");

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
        Assert.Null((await CredentialFlows.RowAsync(host, userId, keyId)).AccessWrapCiphertext);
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
                .SetProperty(c => c.AccessWrapNonce, backup.AccessWrapNonce)
                .SetProperty(c => c.AccessWrapCiphertext, backup.AccessWrapCiphertext)
                .SetProperty(c => c.SealedAccessKey, backup.SealedAccessKey)
                .SetProperty(c => c.RowMac, backup.RowMac));
        }

        using var agent = new SyntheticConsumer(host, key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.SendAsync(HttpMethod.Get, ApiPath)).StatusCode);
    }

    [PostgresFact]
    public async Task AChangedEscrowKeyOrIssuer_FailsTheTag()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (id, _) = await HookAsync(agent, "activity");
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.ApiCredentials.Where(c => c.IssuedBy != null).ExecuteUpdateAsync(u => u.SetProperty(c => c.IssuedBy, (Guid?)null));
            await context.ApiCredentials.Where(c => c.Id == keyId).ExecuteUpdateAsync(u => u.SetProperty(c => c.EscrowPublicKey, RandomNumberGenerator.GetBytes(32)));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.SendAsync(HttpMethod.Get, ApiPath)).StatusCode);
        Assert.Equal("tampered", await WebhookFlows.StateAsync(stage.Browser, id));
    }

    [PostgresFact]
    public async Task AnAccessKeySomeoneElseSealed_IsNotGivenTheNextGroupKey()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (id, secret) = await HookAsync(agent, "activity");
        var manager = await CredentialFlows.RowAsync(stage.Host, stage.UserId, keyId);
        var (_, credential) = await WebhookFlows.RowsAsync(stage.Host, stage.UserId, id);

        // Someone who holds the group key and can write the database seals an access key of their own to the public key,
        // with a genuine wrap of the group key under it.
        using var held = CredentialAccessKey.OpenWithSecret(
            CredentialKeyRows.AccessHeader(credential), WebhookFlows.SecretBytes(secret), new WrappedKey(null, credential.AccessWrapNonce!, credential.AccessWrapCiphertext!));
        using var forged = CredentialAccessKey.Create();
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            var wrap = await context.KeyWraps.SingleAsync(w => w.CredentialId == credential.Id);
            using var groupKey = CredentialKeyRows.OpenGroupWrap(held, wrap, exportable: true);
            context.KeyWraps.Remove(wrap);
            context.KeyWraps.Add(CredentialKeyRows.GroupWrap(forged, credential, TypeGroup.Activity, 1, groupKey));
            await context.SaveChangesAsync();
            var sealedKey = forged.SealToEscrow(manager.EscrowPublicKey!, CredentialKeyRows.AccessSlot(credential));
            await context.ApiCredentials.Where(c => c.Id == credential.Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.SealedAccessKey, sealedKey));
        }

        var (leaked, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        Assert.Equal(HttpStatusCode.NoContent, (await WebhookFlows.DeleteAsync(stage.Browser, leaked, "leaked")).StatusCode);

        Assert.Equal([1], (await CredentialFlows.WrapsAsync(stage.Host, stage.UserId, credential.Id)).Select(w => w.GroupEpoch!.Value));
        await using var check = stage.Host.Contexts.For(stage.UserId);
        Assert.Contains(NoticeKind.CredentialKeyUnusable, await check.Notices.Select(n => n.Kind).ToListAsync());
    }

    [PostgresFact]
    public async Task AKeyRevokedWhileItMakesAHook_MakesNone()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        Assert.True(ManagementToken.TryParse(key, out _, out var secret));
        var manager = await CredentialFlows.RowAsync(stage.Host, stage.UserId, keyId);
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var source = await ManagementKeySource.LoadAsync(context, manager, secret, CancellationToken.None);
        await CredentialFlows.RevokeAsync(stage.Browser, keyId, "leaked");

        await using var scope = stage.Host.Factory.Services.CreateAsyncScope();
        var (outcome, issued) = await scope.ServiceProvider.GetRequiredService<WebhookIssuer>()
            .IssueAsync(stage.UserId, source, new WebhookSpec("late", WebhookFlows.Url, [TypeGroup.Activity], null), null, CancellationToken.None);

        Assert.NotEqual(WebhookOutcome.Done, outcome);
        Assert.Null(issued);
        Assert.False(await context.Webhooks.AnyAsync());
    }
}
