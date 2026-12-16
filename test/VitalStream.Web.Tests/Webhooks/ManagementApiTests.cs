// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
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
    public async Task EachScope_AllowsOnlyItsOwn()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await stage.CreatedAsync("activity");
        using var reader = new SyntheticConsumer(stage.Host, (await KeyAsync(stage.Browser, ["activity"], manage: false)).Key);
        using var manager = new SyntheticConsumer(stage.Host, (await KeyAsync(stage.Browser, ["activity"], deliveries: false)).Key);

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(reader, HttpMethod.Get, $"{ApiPath}/{id}/deliveries")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(manager, HttpMethod.Get, $"{ApiPath}/{id}/deliveries")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(reader, HttpMethod.Post, ApiPath, await BodyAsync(manager, "activity"))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(reader, HttpMethod.Delete, $"{ApiPath}/{id}")).Status);
        foreach (var action in new[] { "rotate", "pause", "resume", "ping" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(reader, HttpMethod.Post, $"{ApiPath}/{id}/{action}", action == "rotate" ? await ReissueAsync(manager, ["activity"]) : null)).Status);
        }
    }

    [PostgresFact]
    public async Task AManagementKey_ReachesNothingElse_AndOtherKeysDoNotReachTheManagementApi()
    {
        await using var stage = await WebhookStage.StartAsync();
        await stage.UploadAsync(1);
        var (_, key) = await KeyAsync(stage.Browser, ["activity"]);
        var (_, hookSecret) = await stage.CreatedAsync("activity");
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
        var (userId, browser) = await CredentialFlows.AccountAsync(host);
        var publicKey = ReceiverKey.PublicText;
        foreach (var body in new object[]
        {
            new { name = "x", manage = true, groups = new[] { "sleep" } },
            new { name = "x", manage = true, groups = new[] { "sleep" }, publicKey = "not a key" },
            new { name = "x", manage = true, publicKey, groups = new[] { "location" } },
            new { name = "x", manage = true, publicKey, groups = new[] { "device" }, confirmedGroups = new[] { "location" } },
            new { name = "x", manage = true, publicKey, groups = Array.Empty<string>() },
            new { name = "x", manage = true, publicKey, groups = new[] { "unknown" } },
            new { name = "x", publicKey, groups = new[] { "sleep" } },
            new { name = "x", manage = true, publicKey, groups = new[] { "sleep" }, expiresInHours = 169 },
            new { name = "x", manage = true, publicKey, groups = new[] { "sleep" }, expiresInHours = 0 },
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

    [PostgresFact]
    public async Task TheServer_KeepsNothingThatOpensAnAgentsOrAHooksKeys()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (keyId, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (id, _) = await HookAsync(agent, "activity");

        foreach (var row in new[] { await CredentialFlows.RowAsync(stage.Host, stage.UserId, keyId), (await WebhookFlows.RowsAsync(stage.Host, stage.UserId, id)).Credential })
        {
            Assert.NotNull(row.PublicKey);
        }
    }

    [PostgresFact]
    public async Task AKey_GetsNotFound_OnAHookBeyondItsGroups()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (_, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (own, _) = await HookAsync(agent, "activity");
        var (other, _) = await stage.CreatedAsync("activity", "vitals");

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(agent, HttpMethod.Get, $"{ApiPath}/{own}")).Status);
        Assert.Equal([own], (await SendAsync(agent, HttpMethod.Get, ApiPath)).Body.EnumerateArray().Select(h => h.GetProperty("id").GetGuid()));
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(agent, HttpMethod.Get, $"{ApiPath}/{other}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(agent, HttpMethod.Get, $"{ApiPath}/{other}/deliveries")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(agent, HttpMethod.Delete, $"{ApiPath}/{other}")).Status);
        foreach (var action in new[] { "rotate", "pause", "resume", "ping", $"deliveries/{Guid.NewGuid()}/redeliver" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{other}/{action}", action == "rotate" ? await ReissueAsync(agent, ["activity"]) : null)).Status);
        }

        Assert.Equal("active", await WebhookFlows.StateAsync(stage.Browser, other));
    }

    [PostgresFact]
    public async Task AllOperationsButANewSecret_Work_OnAHookThePhoneGranted()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (_, key) = await KeyAsync(stage.Browser, ["activity", "vitals"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (id, first) = await HookAsync(agent, "activity");
        await stage.GrantAsync(WebhookFlows.CredentialId(first), ["activity"]);
        await stage.UploadAsync(1);
        await stage.RunAsync();
        var hook = $"{ApiPath}/{id}";

        Assert.Single(stage.Sender.Messages, m => m.Event == "records");
        Assert.Equal("active", (await SendAsync(agent, HttpMethod.Get, hook)).Body.GetProperty("state").GetString());
        Assert.Single((await SendAsync(agent, HttpMethod.Get, ApiPath)).Body.EnumerateArray());
        var delivery = Assert.Single((await SendAsync(agent, HttpMethod.Get, hook + "/deliveries")).Body.EnumerateArray()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await SendAsync(agent, HttpMethod.Post, $"{hook}/deliveries/{delivery}/redeliver")).Status);
        Assert.Equal(HttpStatusCode.Accepted, (await SendAsync(agent, HttpMethod.Post, hook + "/ping")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(agent, HttpMethod.Post, hook + "/pause")).Status);
        Assert.Equal("paused", await WebhookFlows.StateAsync(stage.Browser, id));
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(agent, HttpMethod.Post, hook + "/resume")).Status);
        Assert.Equal("active", await WebhookFlows.StateAsync(stage.Browser, id));

        // A new secret needs keys the server wraps: the phone's account refuses it.
        var rotate = await SendAsync(agent, HttpMethod.Post, hook + "/rotate", await ReissueAsync(agent, ["activity"]));
        Assert.Equal(HttpStatusCode.Conflict, rotate.Status);
        Assert.Equal("phone_keys", rotate.Body.GetProperty("reason").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(agent, HttpMethod.Delete, hook)).Status);
        Assert.Empty((await SendAsync(agent, HttpMethod.Get, ApiPath)).Body.EnumerateArray());
    }

    [PostgresFact]
    public async Task AKey_CannotUndoTheOwnersPause_OnlyItsOwn()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (_, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (id, _) = await stage.CreatedAsync("activity");
        Task<(HttpStatusCode Status, System.Text.Json.JsonElement Body)> Ask(string action) => SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{id}/{action}");

        // Its own pause it may undo; not one the owner made too.
        Assert.Equal(HttpStatusCode.NoContent, (await Ask("pause")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await Ask("resume")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await Ask("pause")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Browser.PostAsync($"/account/webhooks/{id}/pause", new { })).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await Ask("resume")).Status);
        Assert.Equal("paused", await WebhookFlows.StateAsync(stage.Browser, id));
    }
}
