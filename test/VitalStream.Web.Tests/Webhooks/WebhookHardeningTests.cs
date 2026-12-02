// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Findings of the security review: pausing, stopping, catching up, and fair turns.</summary>
[Trait("Db", "Postgres")]
public sealed class WebhookHardeningTests
{
    [PostgresFact]
    public async Task APausedHook_SendsNoRecords_NotEvenAgain_ButAPing()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(1);
        await stage.RunAsync();
        var first = Assert.Single(await stage.LogAsync());
        Assert.Equal(HttpStatusCode.Accepted, await PostAsync(stage, $"{id}/deliveries/{first.Id}/redeliver"));

        await PostAsync(stage, $"{id}/pause");

        Assert.Equal(0, await stage.RunAsync());
        Assert.Contains(await stage.LogAsync(), d => d.Manual && d.Failure == WebhookSendResult.Cancelled);
        Assert.Equal(HttpStatusCode.Conflict, await PostAsync(stage, $"{id}/deliveries/{first.Id}/redeliver"));
        Assert.Equal(HttpStatusCode.Accepted, await PostAsync(stage, $"{id}/ping"));
        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal("ping", stage.Body(1).GetProperty("event").GetString());
    }

    [PostgresFact]
    public async Task AHookBehindForLongerThanDeletionMarkersLive_IsToldToResync_ThenGetsEverythingAgain()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        var kept = await stage.UploadAsync(1);
        var gone = await stage.UploadAsync(1);
        await stage.RunAsync();
        await PostAsync(stage, $"{id}/pause");
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            // Deleted while paused, and the marker purged.
            await context.Samples.Where(s => s.Uuid == gone[0]).ExecuteDeleteAsync();
        }

        stage.Host.Clock.Advance(TimeSpan.FromDays(31));
        await new WebhookLifecycleProbe(stage.Host).ResumeAsync(stage.UserId, id);
        while (await stage.RunAsync() > 0)
        {
        }

        Assert.Equal(["records", "resync", "records"], Enumerable.Range(0, 3).Select(i => stage.Body(i).GetProperty("event").GetString()));
        Assert.Equal(kept, stage.Body(2).GetProperty("records").EnumerateArray().Select(r => r.GetProperty("uuid").GetGuid()));
        Assert.Equal(3, stage.Sender.Messages.Count);
    }

    [PostgresFact]
    public async Task AQuietHook_IsNeverToldToResync()
    {
        await using var stage = await WebhookStage.StartAsync();
        await CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(1);
        await stage.RunAsync();
        for (var day = 0; day < 40; day++)
        {
            stage.Host.Clock.Advance(TimeSpan.FromDays(1));
            await stage.RunAsync();
        }

        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.Samples.ExecuteUpdateAsync(u => u.SetProperty(s => s.DeletedAt, stage.Host.Clock.Now));
        }

        await stage.RunAsync();

        Assert.Equal(["records", "records"], Enumerable.Range(0, stage.Sender.Messages.Count).Select(i => stage.Body(i).GetProperty("event").GetString()));
    }

    [PostgresFact]
    public async Task ARefusedHook_IsMarkedStopped_AndWhatWaitedIsGivenUp()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        await PostAsync(stage, $"{id}/ping");
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.Webhooks.ExecuteUpdateAsync(u => u.SetProperty(h => h.Url, "https://evil.example.test/"));
        }

        Assert.Equal(0, await stage.RunAsync());

        Assert.Equal(WebhookState.Stopped, (await RowsAsync(stage.Host, stage.UserId, id)).Webhook.State);
        Assert.Equal(WebhookDeliveryStatus.Failed, Assert.Single(await stage.LogAsync()).Status);
        Assert.Equal(HttpStatusCode.Conflict, await PostAsync(stage, $"{id}/ping"));
        Assert.Empty(stage.Sender.Messages);
    }

    [PostgresFact]
    public async Task AHookThatThrows_WaitsLikeAFailedOne()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(1);
        stage.Sender.Meanwhile = () => throw new InvalidOperationException("synthetic");

        Assert.Equal(0, await stage.RunAsync());
        Assert.Equal(0, await stage.RunAsync());

        Assert.Single(stage.Sender.Messages);
        Assert.Equal(1, (await RowsAsync(stage.Host, stage.UserId, id)).Webhook.ConsecutiveFailures);
        stage.Sender.Meanwhile = null;
        stage.Host.Clock.Advance(WebhookPolicy.Backoff(1));
        Assert.Equal(1, await stage.RunAsync());
    }

    [PostgresFact]
    public async Task PausedWhileTheBodyIsMade_NothingIsSent()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(1);

        // A trigger pauses the hook when its attempt is counted, between making the body and sending it.
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.Database.ExecuteSqlRawAsync(
                """
                CREATE FUNCTION synthetic_pause() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN UPDATE webhooks SET state = 'Paused' WHERE user_id = NEW.user_id; RETURN NEW; END $$;
                CREATE TRIGGER synthetic_pause AFTER INSERT ON webhook_usage FOR EACH ROW EXECUTE FUNCTION synthetic_pause();
                """);
        }

        Assert.Equal(0, await stage.RunAsync());

        Assert.Empty(stage.Sender.Messages);
        Assert.Equal(WebhookState.Paused, (await RowsAsync(stage.Host, stage.UserId, id)).Webhook.State);
    }

    [PostgresFact]
    public async Task ARound_DoesNotWaitForASlowTarget_AndServesAnAccountOnce()
    {
        await using var stage = await WebhookStage.StartAsync();
        await CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(1);
        var release = new TaskCompletionSource();
        stage.Sender.Meanwhile = () => release.Task;
        var worker = stage.Host.Factory.Services.GetRequiredService<WebhookWorker>();

        var first = Assert.Single(await worker.StartRoundAsync(CancellationToken.None));
        Assert.Empty(await worker.StartRoundAsync(CancellationToken.None));
        Assert.False(first.IsCompleted);

        release.SetResult();
        Assert.Equal(1, await first);
    }

    [PostgresFact]
    public async Task TheHookThatWaitedLongest_IsNext_HoweverOftenAnotherFails()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (failing, _) = await CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(1);
        stage.Sender.Answer = WebhookSendResult.FromStatus(500);
        await stage.RunAsync();
        var (fresh, _) = await CreatedAsync(stage.Browser, "activity");
        await PostAsync(stage, $"{fresh}/ping");
        stage.Host.Clock.Advance(WebhookPolicy.Backoff(1));
        stage.Sender.Messages.Clear();

        await stage.RunAsync();

        Assert.Equal([fresh, failing], Enumerable.Range(0, 2).Select(i => stage.Body(i).GetProperty("webhookId").GetGuid()));
    }

    [PostgresFact]
    public async Task NewSecretsPerDay_AreLimited_AndOtherPortsRefused()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        for (var i = 0; i < WebhookPolicy.RotationsPerDay; i++)
        {
            await RotatedAsync(stage.Browser, id);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await PostAsync(stage, $"{id}/rotate"));
        Assert.True(await MayDeliverAsync(stage.Host, stage.UserId, id));
        var port = await stage.Browser.PostAsync("/account/webhooks", new { name = "port", url = "https://hooks.example.test:22/", publicKey = ReceiverKey.PublicText, groups = new[] { "activity" } });
        Assert.Equal(HttpStatusCode.BadRequest, port.StatusCode);
    }

    private static async Task<HttpStatusCode> PostAsync(WebhookStage stage, string path) =>
        (await stage.Browser.PostAsync("/account/webhooks/" + path, new { })).StatusCode;
}
