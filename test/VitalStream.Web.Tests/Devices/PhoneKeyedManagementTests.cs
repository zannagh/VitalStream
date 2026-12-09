// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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
/// phone with the key that made it.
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
        Assert.Equal(("new", "Synthetic agent", false), (entry.GetProperty("pausedFor").GetString(), entry.GetProperty("madeBy").GetString(), entry.GetProperty("madeByRevoked").GetBoolean()));

        var grant = Grant(moved, credential.Id, host.Clock.GetUtcNow());
        await ListAsync(host, moved, grant);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, credential.Id, grant))).StatusCode);
        Assert.Equal(WebhookState.Active, (await WebhookFlows.RowsAsync(host, moved.UserId, hookId)).Webhook.State);
    }

    [PostgresFact]
    public async Task WrapsAreRefused_AGroupNotGivenIsForbidden_AndARevokedMakerIsShownToThePhone()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        var (keyId, key) = await KeyAsync(browser, ["vitals"]);
        using var agent = new SyntheticConsumer(host, key);

        var wrapped = new { name = "Synthetic hook", url = WebhookFlows.Url, publicKey = ReceiverKey.PublicText, groups = new[] { "vitals" }, credentialId = Guid.NewGuid(), wraps = new[] { new { wrapId = Guid.NewGuid(), group = "vitals", groupEpoch = 1 } } };
        var (status, refusal) = await SendAsync(agent, HttpMethod.Post, ApiPath, wrapped);
        Assert.Equal((HttpStatusCode.Conflict, "phone_keys"), (status, refusal.GetProperty("reason").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(agent, HttpMethod.Post, ApiPath, Body(["sleep"]))).Status);

        var (_, created) = await SendAsync(agent, HttpMethod.Post, ApiPath, Body(["vitals"]));
        var (_, credential) = await WebhookFlows.RowsAsync(host, moved.UserId, created.GetProperty("id").GetGuid());
        using (var revoked = await CredentialFlows.RevokeAsync(browser, keyId))
        {
            Assert.True(revoked.IsSuccessStatusCode);
        }

        Assert.True((await EntryAsync(moved, credential.Id)).GetProperty("madeByRevoked").GetBoolean());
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

    private static object Body(string[] groups) =>
        new { name = "Synthetic hook", url = WebhookFlows.Url, publicKey = ReceiverKey.PublicText, groups, credentialId = Guid.NewGuid(), wraps = Array.Empty<object>() };

    private static async Task<JsonElement> EntryAsync(MovedWithClients moved, Guid credentialId)
    {
        using var listed = await moved.Phone.GetAsync(GrantsPath);
        return (await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == credentialId).Clone();
    }
}
