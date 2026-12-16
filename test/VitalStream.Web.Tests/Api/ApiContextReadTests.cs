// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Api.ApiReadFlows;
using static VitalStream.Web.Tests.Webhooks.ContextFlows;

namespace VitalStream.Web.Tests.Api;

/// <summary>API reads of location and device data follow the account's context switch.</summary>
[Trait("Db", "Postgres")]
public sealed class ApiContextReadTests
{
    [PostgresFact]
    public async Task WhileOff_ContextPagesAndSamplesAre423_TheFeedKeepsOnlyTheirDeletions_AndHealthReadsGoOn()
    {
        await using var stage = await ContextStageAsync();
        var (_, consumer) = await ContextConsumerAsync(stage, "location", "activity");
        var places = await stage.UploadAsync(2, "location", LocationType);
        var steps = await stage.UploadAsync(1);
        await using (var writer = stage.Host.Contexts.For(stage.UserId))
        {
            await writer.Samples.Where(s => s.Uuid == places[1]).ExecuteUpdateAsync(u => u.SetProperty(s => s.DeletedAt, stage.Host.Clock.GetUtcNow()));
        }

        await SwitchAsync(stage, on: false);

        Assert.Equal(HttpStatusCode.Locked, await StatusAsync(consumer, SamplesPath(LocationType)));
        Assert.Equal(HttpStatusCode.Locked, await StatusAsync(consumer, "/api/v1/samples/" + places[0]));
        Assert.Equal(steps, Records(await OkAsync(consumer, SamplesPath())).Select(r => r.Uuid));
        var feed = Records(await OkAsync(consumer, ChangesPath()));
        Assert.Equal([(places[1], "deleted"), (steps[0], "stored")], feed.OrderBy(r => r.Change, StringComparer.Ordinal).Select(r => (r.Uuid, r.Change)));

        await SwitchAsync(stage, on: true);
        Assert.Equal([places[0]], Records(await OkAsync(consumer, SamplesPath(LocationType))).Select(r => r.Uuid));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(consumer, "/api/v1/samples/" + places[0]));
    }

    [PostgresFact]
    public async Task WhileNotVouchedFor_ContextPagesAreRefused()
    {
        await using var stage = await WebhookStage.StartAsync();
        var older = await HeadAsync(stage);
        await SwitchAsync(stage, on: true);
        var (_, consumer) = await ContextConsumerAsync(stage, "location");
        await stage.UploadAsync(1, "location", LocationType);
        var current = await HeadAsync(stage);
        await SetHeadAsync(stage, older);

        // The reader's grant is checked against the same phone head, which nobody vouches for: no grant is in force, so the
        // read is refused before the switch is asked (the 423 of a server-held manifest).
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(consumer, SamplesPath(LocationType)));

        await SetHeadAsync(stage, current);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(consumer, SamplesPath(LocationType)));
    }

    [PostgresFact]
    public async Task TypesAndSyncStatus_ListContextGroupsOnlyWhileTheSwitchIsOn()
    {
        await using var stage = await ContextStageAsync();
        var (id, consumer) = await ContextConsumerAsync(stage, "location", "device", "activity");
        await stage.UploadAsync(1, "location", LocationType);
        await stage.UploadAsync(1, "device", WifiType);
        await stage.UploadAsync(1);
        string[] all = [StepType, LocationType, WifiType];

        Assert.Equal(all.Order(StringComparer.Ordinal), await TypesAsync(consumer));
        Assert.Equal(["activity", "device", "location"], await GroupsAsync(consumer));

        // Off leaves the device group out of the phone's manifest, so the phone grants the reader the rest again.
        await SwitchAsync(stage, on: false);
        await stage.GrantAsync(id, ["activity", "location"], days: 30);
        Assert.Equal([StepType], await TypesAsync(consumer));
        Assert.Equal(["activity"], await GroupsAsync(consumer));

        await SwitchAsync(stage, on: true);
        await stage.GrantAsync(id, ["activity", "device", "location"], days: 30);
        Assert.Equal(all.Order(StringComparer.Ordinal), await TypesAsync(consumer));
    }

    [PostgresFact]
    public async Task TypesAndSyncStatus_LeaveContextGroupsOut_WhileNotVouchedFor()
    {
        await using var stage = await WebhookStage.StartAsync();
        var older = await HeadAsync(stage);
        await SwitchAsync(stage, on: true);
        var (_, consumer) = await ContextConsumerAsync(stage, "location");
        await stage.UploadAsync(1, "location", LocationType);
        await SetHeadAsync(stage, older);

        Assert.Empty(await TypesAsync(consumer));
        Assert.Empty(await GroupsAsync(consumer));
    }

    private static async Task<List<string?>> TypesAsync(SyntheticConsumer consumer) =>
        [.. (await OkAsync(consumer, "/api/v1/types")).GetProperty("types").EnumerateArray().Select(t => t.GetProperty("type").GetString())];

    private static async Task<List<string?>> GroupsAsync(SyntheticConsumer consumer) =>
        [.. (await OkAsync(consumer, "/api/v1/sync-status")).GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("group").GetString())];

    // A read credential for context groups needs the owner's confirmation of them, as the web form asks, and the phone's grant.
    private static async Task<(Guid Id, SyntheticConsumer Consumer)> ContextConsumerAsync(WebhookStage stage, params string[] groups)
    {
        var body = new
        {
            name = "Synthetic consumer", readGroups = groups, confirmedReadGroups = groups.Where(g => g is "location" or "device").ToArray(),
            readsOwnWrites = false, publicKey = ReceiverKey.PublicText,
        };
        var (id, credential) = await CredentialFlows.CreatedAsync(stage.Browser, body);
        await stage.GrantAsync(id, groups, days: 30);
        return (id, new SyntheticConsumer(stage.Host, credential));
    }

    private static List<(Guid Uuid, string Change)> Records(System.Text.Json.JsonElement page) =>
        [.. page.GetProperty("records").EnumerateArray().Select(r => (r.GetProperty("uuid").GetGuid(), r.GetProperty("change").GetString()!))];
}
