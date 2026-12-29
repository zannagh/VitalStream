// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Management keys on a phone-keyed account (PR 12b): made after a fresh passkey sign-in with no group keys and no
/// approval; each webhook the agent makes is made without keys, paused until the phone approves it, and listed for the
/// phone with the key that made it. A key revoked or run out ends the webhooks it made that were never approved; one
/// revoked as leaked ends every webhook it made.
/// </summary>
public sealed class PhoneKeyedManagementTests
{
    [PostgresFact]
    public async Task AnAgentsWebhook_WaitsForThePhone_AndRunsAfterItsGrant()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        var (keyId, key) = await KeyAsync(browser, ["vitals"]);
        var manager = await CredentialFlows.RowAsync(host, moved.UserId, keyId);
        Assert.Null(manager.PausedAt);
        using var agent = new SyntheticConsumer(host, key);

        var keys = (await SendAsync(agent, HttpMethod.Get, ApiPath + "/keys")).Body;
        Assert.True(keys.GetProperty("awaitsPhone").GetBoolean());
        Assert.Empty(keys.GetProperty("groups").EnumerateArray());

        var (status, created) = await SendAsync(agent, HttpMethod.Post, ApiPath, Body(["vitals"]));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(created.GetProperty("awaitsPhone").GetBoolean());
        var hookId = created.GetProperty("id").GetGuid();
        var (hook, credential) = await WebhookFlows.RowsAsync(host, moved.UserId, hookId);
        Assert.Equal((WebhookState.Paused, CredentialPause.New), (hook.State, credential.PauseReason));
        Assert.Equal((keyId, keyId), (hook.CreatedBy!.Value, credential.IssuedBy!.Value));

        // Only the phone resumes it, and only the phone can give it keys.
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{hookId}/resume")).Status);
        var (rotated, refusal) = await SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{hookId}/rotate", new { publicKey = ReceiverKey.PublicText, credentialId = Guid.NewGuid(), wraps = Array.Empty<object>() });
        Assert.Equal((HttpStatusCode.Conflict, "phone_keys"), (rotated, refusal.GetProperty("reason").GetString()));

        var entry = await EntryAsync(moved, credential.Id);
        Assert.Equal(("new", "Synthetic agent"), (entry.GetProperty("pausedFor").GetString(), entry.GetProperty("madeBy").GetString()));

        var grant = Grant(moved, credential.Id, host.Clock.GetUtcNow());
        await ListAsync(host, moved, grant);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, credential.Id, grant))).StatusCode);
        Assert.Equal(WebhookState.Active, (await WebhookFlows.RowsAsync(host, moved.UserId, hookId)).Webhook.State);
    }

    [PostgresFact]
    public async Task WrapsAreRefused_AGroupNotGivenIsForbidden_AndTheServerPicksTheId()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        var (_, key) = await KeyAsync(browser, ["vitals"]);
        using var agent = new SyntheticConsumer(host, key);

        var wrapped = new { name = "Synthetic hook", url = WebhookFlows.Url, publicKey = ReceiverKey.PublicText, groups = new[] { "vitals" }, credentialId = Guid.NewGuid(), wraps = new[] { new { wrapId = Guid.NewGuid(), group = "vitals", groupEpoch = 1 } } };
        var (status, refusal) = await SendAsync(agent, HttpMethod.Post, ApiPath, wrapped);
        Assert.Equal((HttpStatusCode.Conflict, "phone_keys"), (status, refusal.GetProperty("reason").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(agent, HttpMethod.Post, ApiPath, Body(["sleep"]))).Status);

        var asked = Guid.NewGuid();
        var (_, created) = await SendAsync(agent, HttpMethod.Post, ApiPath, Body(["vitals"], asked));
        var (_, credential) = await WebhookFlows.RowsAsync(host, moved.UserId, created.GetProperty("id").GetGuid());
        Assert.NotEqual(asked, credential.Id);
    }

    [PostgresFact]
    public async Task RevokingTheKey_EndsTheWebhooksItMadeThatThePhoneNeverApproved_AndKeepsTheApprovedOnes()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        var (keyId, key) = await KeyAsync(browser, ["vitals"]);
        using var agent = new SyntheticConsumer(host, key);
        var (approvedHook, approved) = await AgentHookAsync(host, moved, agent);
        var grant = Grant(moved, approved, host.Clock.GetUtcNow());
        await ListAsync(host, moved, grant);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, approved, grant))).StatusCode);
        var (waitingHook, waiting) = await AgentHookAsync(host, moved, agent);

        using (var revoked = await CredentialFlows.RevokeAsync(browser, keyId))
        {
            Assert.True(revoked.IsSuccessStatusCode);
        }

        var ended = await WebhookFlows.RowsAsync(host, moved.UserId, waitingHook);
        Assert.Equal(WebhookState.Stopped, ended.Webhook.State);
        Assert.NotNull(ended.Credential.RevokedAt);
        Assert.Equal(WebhookState.Active, (await WebhookFlows.RowsAsync(host, moved.UserId, approvedHook)).Webhook.State);
        Assert.False(await ListedAsync(moved, waiting));
        Assert.True(await ListedAsync(moved, approved));
    }

    [PostgresFact]
    public async Task AKeyThatRanOut_TakesItsUnapprovedWebhooksOffTheList_RefusesTheirGrant_AndTheSweepEndsThem()
    {
        // Run the expiry sweep explicitly, after checking the grant refusal while the webhook credential is still live.
        await using var host = IdentityHost.Start(("VitalStream:Webhooks:Deliver", "false"));
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        var (_, key) = await KeyAsync(browser, ["vitals"], hours: 1);
        using var agent = new SyntheticConsumer(host, key);
        var (hookId, credentialId) = await AgentHookAsync(host, moved, agent);

        host.Clock.Advance(TimeSpan.FromHours(2));
        Assert.False(await ListedAsync(moved, credentialId));
        var grant = Grant(moved, credentialId, host.Clock.GetUtcNow());
        await ListAsync(host, moved, grant);
        using (var refused = await PostAsync(moved, Upload(moved, credentialId, grant)))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("stopped", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());
        }

        using (var scope = host.Factory.Services.CreateScope())
        {
            var services = scope.ServiceProvider;
            await ManagementKeyExpiry.SweepAsync(
                services.GetRequiredService<BoundContextFactory>(), services.GetRequiredService<CredentialRevocation>(), host.Clock.GetUtcNow(), CancellationToken.None);
        }

        var ended = await WebhookFlows.RowsAsync(host, moved.UserId, hookId);
        Assert.Equal(WebhookState.Stopped, ended.Webhook.State);
        Assert.NotNull(ended.Credential.RevokedAt);
    }

    [PostgresFact]
    public async Task ALeakedKey_EndsEveryWebhookItMade_AfterAFreshSignIn_AndALeakedReaderEndsAtOnce()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        var (keyId, key) = await KeyAsync(browser, ["vitals"]);
        using var agent = new SyntheticConsumer(host, key);
        var (approvedHook, approved) = await AgentHookAsync(host, moved, agent);
        var grant = Grant(moved, approved, host.Clock.GetUtcNow());
        await ListAsync(host, moved, grant);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, approved, grant))).StatusCode);
        var (waitingHook, _) = await AgentHookAsync(host, moved, agent);

        using (var reader = await CredentialFlows.RevokeAsync(browser, moved.ReaderId, "leaked"))
        {
            Assert.Equal(HttpStatusCode.NoContent, reader.StatusCode);
        }

        var leakedReader = await CredentialFlows.RowAsync(host, moved.UserId, moved.ReaderId);
        Assert.True(leakedReader.RevokedAt is not null && leakedReader.RevokedForCause);

        host.Clock.Advance(TimeSpan.FromMinutes(11));
        using (var stale = await CredentialFlows.RevokeAsync(browser, keyId, "leaked"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, stale.StatusCode);
        }

        using var fresh = await IdentityFlows.SignedInAsync(host, moved.UserId);
        using (var revoked = await CredentialFlows.RevokeAsync(fresh, keyId, "leaked"))
        {
            Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        }

        foreach (var hook in new[] { approvedHook, waitingHook })
        {
            var (webhook, credential) = await WebhookFlows.RowsAsync(host, moved.UserId, hook);
            Assert.Equal(WebhookState.Stopped, webhook.State);
            Assert.NotNull(credential.RevokedAt);
        }

        Assert.True((await CredentialFlows.RowAsync(host, moved.UserId, keyId)).RevokedForCause);
    }

    [PostgresFact]
    public async Task AnOldSignInMakesNoManagementKey()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        using var response = await browser.PostAsync("/account/management-keys", new { name = "Synthetic agent", manage = true, readDeliveries = true, groups = new[] { "vitals" }, confirmedGroups = new[] { "vitals" }, publicKey = ReceiverKey.PublicText });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static object Body(string[] groups, Guid? credentialId = null) =>
        new { name = "Synthetic hook", url = WebhookFlows.Url, publicKey = ReceiverKey.PublicText, groups, credentialId = credentialId ?? Guid.NewGuid(), wraps = Array.Empty<object>() };

    // A vitals webhook the agent makes: its id and its key's id.
    private static async Task<(Guid HookId, Guid CredentialId)> AgentHookAsync(IdentityHost host, MovedWithClients moved, SyntheticConsumer agent)
    {
        var (status, created) = await SendAsync(agent, HttpMethod.Post, ApiPath, Body(["vitals"]));
        Assert.Equal(HttpStatusCode.OK, status);
        var hookId = created.GetProperty("id").GetGuid();
        return (hookId, (await WebhookFlows.RowsAsync(host, moved.UserId, hookId)).Credential.Id);
    }

    private static async Task<bool> ListedAsync(MovedWithClients moved, Guid credentialId)
    {
        using var listed = await moved.Phone.GetAsync(GrantsPath);
        return (await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Any(e => e.GetProperty("id").GetGuid() == credentialId);
    }

    private static async Task<JsonElement> EntryAsync(MovedWithClients moved, Guid credentialId)
    {
        using var listed = await moved.Phone.GetAsync(GrantsPath);
        return (await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == credentialId).Clone();
    }
}
