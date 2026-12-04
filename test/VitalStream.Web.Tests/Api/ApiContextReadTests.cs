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
    public async Task WhileNotVouchedFor_ContextPagesAre423()
    {
        await using var stage = await WebhookStage.StartAsync();
        byte[] older;
        await using (var read = stage.Host.Contexts.For(stage.UserId))
        {
            older = (await read.Users.Select(u => u.Manifest).SingleAsync())!;
        }

        await SwitchAsync(stage, on: true);
        var (_, consumer) = await ContextConsumerAsync(stage, "location");
        await stage.UploadAsync(1, "location", LocationType);
        await using (var writer = stage.Host.Contexts.For(stage.UserId))
        {
            await writer.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, older));
        }

        Assert.Equal(HttpStatusCode.Locked, await StatusAsync(consumer, SamplesPath(LocationType)));
    }

    // A read credential for context groups needs the owner's confirmation of them, as the web form asks.
    private static async Task<(Guid Id, SyntheticConsumer Consumer)> ContextConsumerAsync(WebhookStage stage, params string[] groups)
    {
        var body = new
        {
            name = "Synthetic consumer", readGroups = groups, confirmedReadGroups = groups.Where(g => g is "location" or "device").ToArray(),
            readsOwnWrites = false, publicKey = ReceiverKey.PublicText,
        };
        var (id, credential) = await CredentialFlows.CreatedAsync(stage.Browser, body);
        return (id, new SyntheticConsumer(stage.Host, credential));
    }

    private static List<(Guid Uuid, string Change)> Records(System.Text.Json.JsonElement page) =>
        [.. page.GetProperty("records").EnumerateArray().Select(r => (r.GetProperty("uuid").GetGuid(), r.GetProperty("change").GetString()!))];
}
