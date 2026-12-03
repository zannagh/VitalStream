// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Nothing from before a webhook was made is sent, and nothing at all during the owner's pause, whatever the database says.</summary>
[Trait("Db", "Postgres")]
public sealed class WebhookFloorTests
{
    [PostgresFact]
    public async Task ARewoundCursor_SendsNothingFromBeforeTheWebhook()
    {
        await using var stage = await WebhookStage.StartAsync();
        await stage.UploadAsync(2);
        await CreatedAsync(stage.Browser, "activity");
        var mine = await stage.UploadAsync(1);

        await ChangeAsync(stage, c => c.Webhooks.ExecuteUpdateAsync(u => u.SetProperty(h => h.Cursor, 0)));
        await stage.RunAsync();

        Assert.Equal(mine, Sent(stage));
    }

    [PostgresFact]
    public async Task ALoweredStart_StopsTheWebhook()
    {
        await using var stage = await WebhookStage.StartAsync();
        await stage.UploadAsync(2);
        var (id, _) = await CreatedAsync(stage.Browser, "activity");

        await ChangeAsync(stage, c => c.Webhooks.ExecuteUpdateAsync(u => u.SetProperty(h => h.Cursor, 0).SetProperty(h => h.StartSeq, 0)));
        await stage.RunAsync();

        Assert.Empty(stage.Sender.Messages);
        Assert.Equal("tampered", await StateAsync(stage.Browser, id));
    }

    [PostgresFact]
    public async Task ADeliveryWhoseRangeWasWidened_SendsNothingFromBeforeTheWebhook()
    {
        await using var stage = await WebhookStage.StartAsync();
        await stage.UploadAsync(2);
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        var mine = await stage.UploadAsync(1);
        await stage.RunAsync();
        stage.Sender.Messages.Clear();
        var sent = Assert.Single(await stage.LogAsync());
        await ChangeAsync(stage, c => c.WebhookDeliveries.ExecuteUpdateAsync(u => u.SetProperty(d => d.AfterSeq, 0)));

        await stage.Browser.PostAsync($"/account/webhooks/{id}/deliveries/{sent.Id}/redeliver", new { });
        await stage.RunAsync();

        Assert.Equal(mine, Sent(stage));
    }

    [PostgresFact]
    public async Task AnOwnersPause_UndoneInTheDatabase_SendsNothing()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity");
        await stage.Browser.PostAsync($"/account/webhooks/{id}/pause", new { });
        await stage.UploadAsync(1);

        await ChangeAsync(stage, c => c.Webhooks.ExecuteUpdateAsync(u => u.SetProperty(h => h.State, WebhookState.Active)));
        await stage.RunAsync();
        Assert.Empty(stage.Sender.Messages);

        // Still the owner's to resume, with nothing lost.
        await new WebhookLifecycleProbe(stage.Host).ResumeAsync(stage.UserId, id);
        await stage.RunAsync();
        Assert.Single(stage.Sender.Messages);
    }

    private static async Task ChangeAsync(WebhookStage stage, Func<VitalStreamDbContext, Task<int>> change)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        Assert.NotEqual(0, await change(context));
    }

    private static List<Guid> Sent(WebhookStage stage) =>
        [.. Enumerable.Range(0, stage.Sender.Messages.Count).SelectMany(i => stage.Body(i).GetProperty("records").EnumerateArray()).Select(r => r.GetProperty("uuid").GetGuid())];
}
