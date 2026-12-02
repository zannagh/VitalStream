// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>What a management key can do, and that it can do nothing else.</summary>
[Trait("Db", "Postgres")]
public sealed class ManagementApiTests
{
    [PostgresFact]
    public async Task AHookMadeThroughTheApi_OpensExactlyItsGroups_AndDeliversAfterAGroupRotation()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (_, key) = await KeyAsync(stage.Browser, ["activity", "vitals"]);
        using var agent = new SyntheticConsumer(stage.Host, key);

        var (id, secret) = await HookAsync(agent, "activity");
        Assert.Equal([TypeGroup.Activity], (await WebhookFlows.OpenedAsync(stage.Host, stage.UserId, id, secret)).Select(o => o.Group));

        // Deleting another hook as leaked rotates the group while the owner is unlocked.
        var (leaked, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        Assert.Equal(HttpStatusCode.NoContent, (await WebhookFlows.DeleteAsync(stage.Browser, leaked, "leaked")).StatusCode);
        Assert.Equal([1, 2], (await WebhookFlows.OpenedAsync(stage.Host, stage.UserId, id, secret)).Select(o => o.Epoch).Order());
        await stage.UploadAsync(1, marker: "through the agent ");
        await stage.RunAsync();
        Assert.Equal(["through the agent 0"], WebhookDeliveryTests.Open(stage.Body(0), secret));

        // The management key got the new group key too, and hands on both.
        var (later, laterSecret) = await HookAsync(agent, "activity");
        Assert.Equal([1, 2], (await WebhookFlows.OpenedAsync(stage.Host, stage.UserId, later, laterSecret)).Select(o => o.Epoch).Order());
        var listed = (await WebhookFlows.ListedAsync(stage.Browser)).EnumerateArray().Single(h => h.GetProperty("id").GetGuid() == id);
        Assert.Equal("Synthetic agent", listed.GetProperty("createdByKey").GetString());
    }

    [PostgresFact]
    public async Task AllOperations_Work()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (_, key) = await KeyAsync(stage.Browser, ["activity", "vitals"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (id, first) = await HookAsync(agent, "activity");
        await stage.UploadAsync(1);
        await stage.RunAsync();
        var hook = $"{ApiPath}/{id}";

        Assert.Equal("active", (await SendAsync(agent, HttpMethod.Get, hook)).Body.GetProperty("state").GetString());
        Assert.Single((await SendAsync(agent, HttpMethod.Get, ApiPath)).Body.EnumerateArray());
        var delivery = Assert.Single((await SendAsync(agent, HttpMethod.Get, hook + "/deliveries")).Body.EnumerateArray()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await SendAsync(agent, HttpMethod.Post, $"{hook}/deliveries/{delivery}/redeliver")).Status);
        Assert.Equal(HttpStatusCode.Accepted, (await SendAsync(agent, HttpMethod.Post, hook + "/ping")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(agent, HttpMethod.Post, hook + "/pause")).Status);
        Assert.Equal("paused", await WebhookFlows.StateAsync(stage.Browser, id));
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(agent, HttpMethod.Post, hook + "/resume")).Status);

        var rotated = (await SendAsync(agent, HttpMethod.Post, hook + "/rotate")).Body.GetProperty("secret").GetString()!;
        Assert.NotEqual(first, rotated);
        var regrouped = (await SendAsync(agent, HttpMethod.Put, hook + "/groups", new { groups = new[] { "vitals" } })).Body.GetProperty("secret").GetString()!;
        Assert.Equal([TypeGroup.Vitals], (await WebhookFlows.OpenedAsync(stage.Host, stage.UserId, id, regrouped)).Select(o => o.Group));

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(agent, HttpMethod.Delete, hook)).Status);
        Assert.Empty((await SendAsync(agent, HttpMethod.Get, ApiPath)).Body.EnumerateArray());
    }

    [PostgresFact]
    public async Task AKey_CannotGrantOrTouchOtherGroups()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (_, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (own, _) = await HookAsync(agent, "activity");
        var (other, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity", "vitals");

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(agent, HttpMethod.Post, ApiPath, WebhookFlows.Body("activity", "vitals"))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(agent, HttpMethod.Put, $"{ApiPath}/{own}/groups", new { groups = new[] { "vitals" } })).Status);
        Assert.Equal([own], (await SendAsync(agent, HttpMethod.Get, ApiPath)).Body.EnumerateArray().Select(h => h.GetProperty("id").GetGuid()));
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(agent, HttpMethod.Get, $"{ApiPath}/{other}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(agent, HttpMethod.Get, $"{ApiPath}/{other}/deliveries")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(agent, HttpMethod.Delete, $"{ApiPath}/{other}")).Status);
        foreach (var action in new[] { "rotate", "pause", "resume", "ping", $"deliveries/{Guid.NewGuid()}/redeliver" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{other}/{action}")).Status);
        }

        Assert.Equal("active", await WebhookFlows.StateAsync(stage.Browser, other));
    }

    [PostgresFact]
    public async Task EachScope_AllowsOnlyItsOwn()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        using var reader = new SyntheticConsumer(stage.Host, (await KeyAsync(stage.Browser, ["activity"], manage: false)).Key);
        using var manager = new SyntheticConsumer(stage.Host, (await KeyAsync(stage.Browser, ["activity"], deliveries: false)).Key);

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(reader, HttpMethod.Get, $"{ApiPath}/{id}/deliveries")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(manager, HttpMethod.Get, $"{ApiPath}/{id}/deliveries")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(reader, HttpMethod.Post, ApiPath, WebhookFlows.Body("activity"))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(reader, HttpMethod.Delete, $"{ApiPath}/{id}")).Status);
        foreach (var action in new[] { "rotate", "pause", "resume", "ping" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(reader, HttpMethod.Post, $"{ApiPath}/{id}/{action}")).Status);
        }
    }

    [PostgresFact]
    public async Task AManagementKey_ReachesNothingElse_AndOtherKeysDoNotReachTheManagementApi()
    {
        await using var stage = await WebhookStage.StartAsync();
        await stage.UploadAsync(1);
        var (_, key) = await KeyAsync(stage.Browser, ["activity"]);
        var (_, hookSecret) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        var (_, api) = await CredentialFlows.CreatedAsync(stage.Browser, CredentialFlows.Body(read: ["activity"]));
        string[] elsewhere = ["/api/v1/me", "/api/v1/types", "/api/v1/sync-status", "/api/v1/changes", "/api/v1/samples?type=HKQuantityTypeIdentifierStepCount"];
        foreach (var presented in new[] { key, AsApiCredential(key) })
        {
            using var consumer = new SyntheticConsumer(stage.Host, presented);
            foreach (var path in elsewhere)
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await consumer.SendAsync(HttpMethod.Get, path)).StatusCode);
            }
        }

        // Bearer keys open no account route either: making keys needs the owner's session.
        using var agent = new SyntheticConsumer(stage.Host, key);
        foreach (var path in new[] { "/account/credentials", "/account/management-keys", "/account/webhooks" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await agent.SendAsync(HttpMethod.Get, path)).StatusCode);
        }

        foreach (var presented in new[] { api, "vsm_" + api[3..], hookSecret, "vsm_" + hookSecret[4..], AsApiCredential(key) })
        {
            using var consumer = new SyntheticConsumer(stage.Host, presented);
            Assert.Equal(HttpStatusCode.Unauthorized, (await consumer.SendAsync(HttpMethod.Get, ApiPath)).StatusCode);
        }
    }

    [PostgresFact]
    public async Task MakingAKey_NeedsTheStepUp_ValidInput_AndAtMostSevenDays()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        foreach (var body in new object[]
        {
            new { name = "x", manage = true, groups = Array.Empty<string>() },
            new { name = "x", manage = true, groups = new[] { "unknown" } },
            new { name = "x", groups = new[] { "sleep" } },
            new { name = "x", manage = true, groups = new[] { "sleep" }, expiresInHours = 169 },
            new { name = "x", manage = true, groups = new[] { "sleep" }, expiresInHours = 0 },
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/management-keys", body)).StatusCode);
        }

        var (id, key) = await KeyAsync(browser, ["sleep"]);
        Assert.Equal(TimeSpan.FromHours(24), (await CredentialFlows.RowAsync(host, userId, id)).ExpiresAt - (await CredentialFlows.RowAsync(host, userId, id)).CreatedAt);
        Assert.Empty((await CredentialFlows.ListedAsync(browser)).EnumerateArray());
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/management-keys", new { name = "x", manage = true, groups = new[] { "sleep" } })).StatusCode);
        host.Clock.Advance(TimeSpan.FromHours(25));
        using var agent = new SyntheticConsumer(host, key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.SendAsync(HttpMethod.Get, ApiPath)).StatusCode);
    }
}
