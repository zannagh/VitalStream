// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>The management API on an account whose server holds the keys: agents seal the group keys the server wrapped for them, and a leaked delete rotates groups. They go with the server-keyed core.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedManagementApiTests
{
    [PostgresFact]
    public async Task AHookMadeThroughTheApi_OpensExactlyItsGroups_AndDeliversAfterAGroupRotation()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (_, key) = await KeyAsync(stage.Browser, ["activity", "vitals"]);
        using var agent = new SyntheticConsumer(stage.Host, key);

        var (id, _) = await HookAsync(agent, "activity");
        Assert.Equal([TypeGroup.Activity], (await WebhookFlows.OpenedAsync(stage.Host, stage.UserId, id)).Select(o => o.Group));

        // Deleting another hook as leaked rotates the group while the owner is unlocked.
        var (leaked, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        Assert.Equal(HttpStatusCode.NoContent, (await WebhookFlows.DeleteAsync(stage.Browser, leaked, "leaked")).StatusCode);
        Assert.Equal([1, 2], (await WebhookFlows.OpenedAsync(stage.Host, stage.UserId, id)).Select(o => o.Epoch).Order());
        await stage.UploadAsync(1, marker: "through the agent ");
        await stage.RunAsync();
        Assert.Equal(["through the agent 0"], WebhookDeliveryTests.Open(stage.Body(0)));

        // The management key got the new group key too, and hands on both.
        var (later, _) = await HookAsync(agent, "activity");
        Assert.Equal([1, 2], (await WebhookFlows.OpenedAsync(stage.Host, stage.UserId, later)).Select(o => o.Epoch).Order());
        var listed = (await WebhookFlows.ListedAsync(stage.Browser)).EnumerateArray().Single(h => h.GetProperty("id").GetGuid() == id);
        Assert.Equal("Synthetic agent", listed.GetProperty("createdByKey").GetString());
    }

    [PostgresFact]
    public async Task AllOperations_Work()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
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

        var rotated = (await SendAsync(agent, HttpMethod.Post, hook + "/rotate", await ReissueAsync(agent, ["activity"]))).Body.GetProperty("secret").GetString()!;
        Assert.NotEqual(first, rotated);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(agent, HttpMethod.Post, hook + "/rotate", await ReissueAsync(agent, ["vitals"], change: true))).Status);
        Assert.Equal([TypeGroup.Vitals], (await WebhookFlows.OpenedAsync(stage.Host, stage.UserId, id)).Select(o => o.Group));

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(agent, HttpMethod.Delete, hook)).Status);
        Assert.Empty((await SendAsync(agent, HttpMethod.Get, ApiPath)).Body.EnumerateArray());
    }

    [PostgresFact]
    public async Task AKey_CannotGrantOrTouchOtherGroups()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (_, key) = await KeyAsync(stage.Browser, ["activity"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (own, _) = await HookAsync(agent, "activity");
        var (other, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity", "vitals");

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(agent, HttpMethod.Post, ApiPath, await BodyAsync(agent, "activity", "vitals"))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{own}/rotate", await ReissueAsync(agent, ["activity", "vitals"], change: true))).Status);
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
    public async Task WrapsThatAreMissingDoubledMisSizedOrTaken_AreRefused()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Browser.PostAsync("/account/groups/activity/rotate")).StatusCode);
        var (_, key) = await KeyAsync(stage.Browser, ["activity", "vitals"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        await HookAsync(agent, "activity");
        var (_, hook) = await WebhookFlows.RowsAsync(stage.Host, stage.UserId, (await SendAsync(agent, HttpMethod.Get, ApiPath)).Body[0].GetProperty("id").GetGuid());
        var (fresh, wraps) = await SealAsync(agent, ReceiverKey.Shared, "activity");
        var (_, foreign) = await SealAsync(agent, ReceiverKey.Shared, "vitals");
        object Wrap(int size) => new { wrapId = Guid.NewGuid(), group = "activity", groupEpoch = 2, enc = new byte[32], ciphertext = new byte[size] };
        foreach (var (credentialId, sent) in new (Guid, List<object>)[]
        {
            (Guid.Empty, wraps), (fresh, []), (fresh, [wraps[0]]), (fresh, [.. wraps, wraps[0]]), (fresh, [.. wraps, .. foreign]),
            (fresh, [wraps[0], Wrap(47)]), (hook.Id, wraps),
        })
        {
            var body = new { name = "x", url = WebhookFlows.Url, publicKey = ReceiverKey.PublicText, groups = new[] { "activity" }, credentialId, wraps = sent };
            Assert.Contains((await SendAsync(agent, HttpMethod.Post, ApiPath, body)).Status, new[] { HttpStatusCode.BadRequest, HttpStatusCode.Conflict });
        }

        Assert.Single((await SendAsync(agent, HttpMethod.Get, ApiPath)).Body.EnumerateArray());
    }
}
