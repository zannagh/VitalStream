// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

[Trait("Db", "Postgres")]
public sealed class WebhookRetryTests
{
    [PostgresFact]
    public async Task AFailedDelivery_IsTriedAgainLater_UnderTheSameId_WithAFreshTimestamp()
    {
        await using var stage = await WebhookStage.StartAsync();
        await CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(1);
        stage.Sender.Answer = WebhookSendResult.FromStatus(500);
        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal(0, await stage.RunAsync());

        stage.Host.Clock.Advance(WebhookPolicy.Backoff(1));
        stage.Sender.Answer = WebhookSendResult.FromStatus(200);
        Assert.Equal(1, await stage.RunAsync());

        Assert.Equal(stage.Sender.Messages[0].DeliveryId, stage.Sender.Messages[1].DeliveryId);
        Assert.NotEqual(stage.Sender.Messages[0].Timestamp, stage.Sender.Messages[1].Timestamp);
        Assert.NotEqual(stage.Sender.Messages[0].Signature, stage.Sender.Messages[1].Signature);
        var row = Assert.Single(await stage.LogAsync());
        Assert.Equal((WebhookDeliveryStatus.Delivered, 2, (int?)200), (row.Status, row.Attempts, row.HttpStatus));
    }

    [Fact]
    public void TheWait_DoublesFromThirtySeconds_UpToAnHour()
    {
        Assert.Equal([30, 60, 120, 240], Enumerable.Range(1, 4).Select(n => WebhookPolicy.Backoff(n).TotalSeconds));
        Assert.Equal(3600, WebhookPolicy.Backoff(50).TotalSeconds);
    }

    [PostgresFact]
    public async Task TooManyFailures_PauseTheHookWithOneNotice_AndResumingLosesNothing()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        var uuids = await stage.UploadAsync(2);
        stage.Sender.Answer = new WebhookSendResult(null, WebhookSendResult.Timeout);
        for (var i = 0; i < WebhookPolicy.MaxConsecutiveFailures + 3; i++)
        {
            await stage.RunAsync();
            stage.Host.Clock.Advance(TimeSpan.FromSeconds(3601));
        }

        Assert.Equal(WebhookPolicy.MaxConsecutiveFailures, stage.Sender.Messages.Count);
        Assert.Equal(WebhookState.Failing, (await RowsAsync(stage.Host, stage.UserId, id)).Webhook.State);
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.WebhookPaused));
        }

        stage.Sender.Answer = WebhookSendResult.FromStatus(200);
        Assert.True(await new WebhookLifecycleProbe(stage.Host).ResumeAsync(stage.UserId, id));
        await stage.RunAsync();

        var last = stage.Body(stage.Sender.Messages.Count - 1);
        Assert.Equal(uuids.Order(), last.GetProperty("records").EnumerateArray().Select(r => r.GetProperty("uuid").GetGuid()).Order());
    }

    [PostgresFact]
    public async Task AHook_HasOneAttemptAtATime()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(1);
        var inside = 0;
        stage.Sender.Meanwhile = async () => inside += await stage.DispatchAsync(id) ? 1 : 0;

        Assert.Equal(1, await stage.RunAsync());

        Assert.Equal(0, inside);
        Assert.Single(stage.Sender.Messages);
    }

    [PostgresFact]
    public async Task APing_IsTriedOnce_CarriesNoRecords_AndDoesNotCountAsAFailure()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        stage.Sender.Answer = WebhookSendResult.FromStatus(404);

        Assert.Equal(HttpStatusCode.Accepted, (await stage.Browser.PostAsync($"/account/webhooks/{id}/ping", new { })).StatusCode);
        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal(0, await stage.RunAsync());

        Assert.Equal("ping", stage.Body(0).GetProperty("event").GetString());
        Assert.False(stage.Body(0).TryGetProperty("records", out _));
        Assert.Equal(0, (await RowsAsync(stage.Host, stage.UserId, id)).Webhook.ConsecutiveFailures);
        Assert.Equal(WebhookDeliveryStatus.Failed, Assert.Single(await stage.LogAsync()).Status);
    }

    [PostgresFact]
    public async Task ARedelivery_SendsTheSameRecordsUnderANewId()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(2);
        await stage.RunAsync();
        var first = Assert.Single(await stage.LogAsync());

        var asked = await stage.Browser.PostAsync($"/account/webhooks/{id}/deliveries/{first.Id}/redeliver", new { });
        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        await stage.RunAsync();

        Assert.NotEqual(stage.Sender.Messages[0].DeliveryId, stage.Sender.Messages[1].DeliveryId);
        Assert.Equal(stage.Body(0).GetProperty("records").GetRawText(), stage.Body(1).GetProperty("records").GetRawText());
        Assert.Equal(HttpStatusCode.NotFound, (await stage.Browser.PostAsync($"/account/webhooks/{id}/deliveries/{Guid.NewGuid()}/redeliver", new { })).StatusCode);
    }

    [PostgresFact]
    public async Task AsksPerMinuteAndAttemptsPerMinute_AreLimited()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        for (var i = 0; i < WebhookPolicy.AccountManualPerMinute; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await stage.Browser.PostAsync($"/account/webhooks/{id}/ping", new { })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await stage.Browser.PostAsync($"/account/webhooks/{id}/ping", new { })).StatusCode);
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            // Dropping the log frees nothing: the counters are their own.
            await context.WebhookDeliveries.Where(d => d.Status != WebhookDeliveryStatus.Pending).ExecuteDeleteAsync();
            context.WebhookUsages.Add(new WebhookUsage
            {
                UserId = stage.UserId, Meter = WebhookMeter.BytesPerDay, Used = WebhookPolicy.AccountDailyBytes,
                WindowStart = new DateTimeOffset(stage.Host.Clock.Now.UtcDateTime.Date, TimeSpan.Zero),
            });
            await context.SaveChangesAsync();
        }

        Assert.Equal(0, await stage.RunAsync());
        stage.Host.Clock.Advance(TimeSpan.FromHours(25));
        Assert.Equal(1, await stage.RunAsync());
    }

    [PostgresFact]
    public async Task TheLog_IsDroppedAfterAWeek()
    {
        await using var stage = await WebhookStage.StartAsync();
        await CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(1);
        await stage.RunAsync();

        stage.Host.Clock.Advance(WebhookPolicy.LogRetention + TimeSpan.FromHours(2));
        await stage.RunAsync();

        Assert.Empty(await stage.LogAsync());
    }
}
