// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Api;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>While the account has context data off, a hook passes over stored location and device records for good.</summary>
[Trait("Db", "Postgres")]
public sealed class WebhookContextOffTests
{
    private const string LocationType = "VitalStreamContextLocation";
    private const string WifiType = "VitalStreamContextWifi";

    [PostgresFact]
    public async Task OffWhenTheRangeIsChosen_ContextRecordsAreSkipped_AndHealthRecordsStillGo()
    {
        await using var stage = await ContextStageAsync();
        await CreatedAsync(stage.Browser, "activity", "vitals", "location", "device");
        await stage.UploadAsync(2, "location", LocationType);
        await stage.UploadAsync(1, "device", WifiType);
        await SwitchAsync(stage, on: false);
        var steps = await stage.UploadAsync(2);
        var hearts = await stage.UploadAsync(1, "vitals", ApiReadFlows.HeartType);

        Assert.Equal(1, await stage.RunAsync());

        Assert.Equal(steps.Concat(hearts).Order(), Uuids(stage, 0).Order());
        Assert.DoesNotContain(Groups(stage, 0), g => g is "location" or "device");
        Assert.Equal(0, await stage.RunAsync());
        Assert.Single(stage.Sender.Messages);
    }

    [PostgresFact]
    public async Task OffBetweenQueueingAndSending_TheQueuedDeliveryLeavesThemOut_AlsoWhenRetriedAfterItIsOnAgain()
    {
        await using var stage = await ContextStageAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity", "location");
        await stage.UploadAsync(2, "location", LocationType);
        var steps = await stage.UploadAsync(1);
        await QueueAsync(stage, id);
        await SwitchAsync(stage, on: false);
        stage.Sender.Answer = new WebhookSendResult(null, WebhookSendResult.Connection);

        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal(steps, Uuids(stage, 0));

        await SwitchAsync(stage, on: true);
        stage.Sender.Answer = WebhookSendResult.FromStatus(200);
        stage.Host.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, await stage.RunAsync());

        Assert.Equal(stage.Sender.Messages[0].DeliveryId, stage.Sender.Messages[1].DeliveryId);
        Assert.Equal(steps, Uuids(stage, 1));
        Assert.Equal(0, await stage.RunAsync());
    }

    [PostgresFact]
    public async Task WhileOff_TheDeletionOfAContextRecord_StillGoes_WithoutItsData()
    {
        await using var stage = await ContextStageAsync();
        await CreatedAsync(stage.Browser, "location");
        var places = await stage.UploadAsync(1, "location", LocationType);
        Assert.Equal(1, await stage.RunAsync());
        await SwitchAsync(stage, on: false);
        await stage.Browser.PostForJsonAsync("/account/context/delete");

        Assert.Equal(1, await stage.RunAsync());

        var record = Assert.Single(stage.Body(1).GetProperty("records").EnumerateArray());
        Assert.Equal("deleted", record.GetProperty("change").GetString());
        Assert.Equal(places[0], record.GetProperty("uuid").GetGuid());
        Assert.False(record.TryGetProperty("ciphertext", out _));
    }

    [PostgresFact]
    public async Task TurningItOnAgain_DoesNotSendWhatWasSkipped_NotEvenAfterAResync()
    {
        await using var stage = await ContextStageAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity", "location");
        await stage.UploadAsync(2, "location", LocationType);
        await SwitchAsync(stage, on: false);
        Assert.Equal(0, await stage.RunAsync());

        await SwitchAsync(stage, on: true);
        Assert.Equal(0, await stage.RunAsync());
        Assert.Empty(stage.Sender.Messages);
        var later = await stage.UploadAsync(1, "location", LocationType);
        var steps = await stage.UploadAsync(1);
        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal(later.Concat(steps).Order(), Uuids(stage, 0).Order());

        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.Webhooks.Where(h => h.Id == id)
                .ExecuteUpdateAsync(u => u.SetProperty(h => h.CaughtUpAt, stage.Host.Clock.GetUtcNow() - WebhookPolicy.ResyncAfter));
        }

        while (await stage.RunAsync() > 0)
        {
        }

        Assert.Equal(["records", "resync", "records"], Enumerable.Range(0, 3).Select(i => stage.Body(i).GetProperty("event").GetString()));
        Assert.Equal(later.Concat(steps).Order(), Uuids(stage, 2).Order());
    }

    // A stage whose account has context data on, so location and device records can be stored and hooks made for them.
    private static async Task<WebhookStage> ContextStageAsync()
    {
        var stage = await WebhookStage.StartAsync();
        await SwitchAsync(stage, on: true);
        return stage;
    }

    private static async Task SwitchAsync(WebhookStage stage, bool on)
    {
        using var response = await stage.Browser.PostAsync(on ? "/account/context/enable" : "/account/context/disable");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // What a worker queues for everything stored so far, as if it chose the range just before the owner switched.
    private static async Task QueueAsync(WebhookStage stage, Guid webhookId)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var webhook = await context.Webhooks.AsNoTracking().SingleAsync(h => h.Id == webhookId);
        var newest = await context.Samples.MaxAsync(s => s.ChangeSeq);
        context.WebhookDeliveries.Add(new WebhookDelivery
        {
            Id = Guid.NewGuid(),
            UserId = stage.UserId,
            WebhookId = webhookId,
            Event = WebhookEvent.Records,
            AfterSeq = Math.Max(webhook.Cursor, webhook.StartSeq),
            ThroughSeq = newest,
            CreatedAt = stage.Host.Clock.GetUtcNow(),
        });
        await context.SaveChangesAsync();
    }

    private static List<Guid> Uuids(WebhookStage stage, int index) =>
        [.. stage.Body(index).GetProperty("records").EnumerateArray().Select(r => r.GetProperty("uuid").GetGuid())];

    private static List<string?> Groups(WebhookStage stage, int index) =>
        [.. stage.Body(index).GetProperty("records").EnumerateArray().Select(r => r.GetProperty("group").GetString())];
}
