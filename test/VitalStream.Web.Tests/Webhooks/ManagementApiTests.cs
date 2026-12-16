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
}
