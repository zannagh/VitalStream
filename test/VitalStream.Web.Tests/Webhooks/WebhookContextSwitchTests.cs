// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.Context;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Ui;
using VitalStream.Web.Webhooks;
using static VitalStream.Web.Tests.Webhooks.ContextFlows;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>The edges of the context switch for webhooks: races, a switch nobody vouches for, and a marker a writer resets.</summary>
[Trait("Db", "Postgres")]
public sealed class WebhookContextSwitchTests
{
    [PostgresFact]
    public async Task ARecordStoredAfterTheSwitchCameBackOn_IsNeverPassedOver_ByARangeChosenWhileItWasOff()
    {
        await using var stage = await ContextStageAsync();
        var (id, _) = await stage.CreatedAsync("activity", "location");
        await stage.UploadAsync(1, "location", LocationType);
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var webhook = await context.Webhooks.AsNoTracking().SingleAsync(h => h.Id == id);
        var credential = await context.ApiCredentials.AsNoTracking().SingleAsync(c => c.Id == webhook.CredentialId);

        // In the dispatcher's order: the newest change, then the switch (off), then the range. Between the two reads
        // the owner turns it on again and the phone stores a new point.
        var newest = await SampleQueries.NewestChangeAsync(context, CancellationToken.None);
        await SwitchAsync(stage, on: false);
        var cut = (await WebhookContextCut.ReadAsync(context, Service<ManifestAnchors>(stage), stage.UserId, id, CancellationToken.None))!.Value;
        await SwitchAsync(stage, on: true);
        var later = await stage.UploadAsync(1, "location", LocationType);
        var (through, _, _) = await WebhookRange.NextAsync(context, webhook, credential, cut, newest, stage.Host.Clock.GetUtcNow(), CancellationToken.None);
        await cut.SkipAsync(context, Service<WebhookIntegrity>(stage), id, through, CancellationToken.None);

        Assert.Equal(ContextSwitchState.Off, cut.State);
        Assert.True(await SkippedThroughAsync(stage, id) < await ChangeOfAsync(stage, later[0]));
        await stage.RunAsync();
        Assert.Equal(later, Uuids(stage, 0));
    }

    [PostgresFact]
    public async Task FlagOn_WithAManifestNobodyVouchesFor_HoldsAContextHook_WithoutPassingAnythingOver()
    {
        await using var stage = await WebhookStage.StartAsync();
        var older = await HeadAsync(stage);
        await SwitchAsync(stage, on: true);
        var (held, _) = await stage.CreatedAsync("activity", "location");
        await stage.CreatedAsync("activity");
        var places = await stage.UploadAsync(1, "location", LocationType);
        var steps = await stage.UploadAsync(1);
        var current = await HeadAsync(stage);
        await SetHeadAsync(stage, older);

        // A phone head nobody vouches for also leaves every grant out of force, so the health-only hook waits too.
        Assert.Equal(0, await stage.RunAsync());
        Assert.Empty(stage.Sender.Messages);
        Assert.Equal(0, await SkippedThroughAsync(stage, held));

        await SetHeadAsync(stage, current);
        Assert.Equal(2, await stage.RunAsync());
        var sent = Enumerable.Range(0, 2).Select(i => Uuids(stage, i)).ToList();
        Assert.Contains(sent, uuids => uuids.Order().SequenceEqual(places.Concat(steps).Order()));
        Assert.Contains(sent, uuids => uuids.SequenceEqual(steps));
    }

    [PostgresFact]
    public async Task AHookHeldForAnUnconfirmedSwitch_SaysSoToItsOwner_AndSoDoesAHealthOnlyHook()
    {
        await using var stage = await WebhookStage.StartAsync();
        var older = await HeadAsync(stage);
        await SwitchAsync(stage, on: true);
        var (held, _) = await stage.CreatedAsync("activity", "location");
        var (health, _) = await stage.CreatedAsync("activity");
        var current = await HeadAsync(stage);
        Assert.Null(await WaitingForAsync(stage, held));

        await SetHeadAsync(stage, older);
        Assert.Equal(WebhookView.ContextUnconfirmed, await WaitingForAsync(stage, held));
        Assert.Equal(WebhookView.ContextUnconfirmed, await WaitingForAsync(stage, health));
        Assert.Contains("health records included", (await stage.Browser.OpenAsync("/webhooks")).Text, StringComparison.Ordinal);

        await SetHeadAsync(stage, current);
        Assert.Null(await WaitingForAsync(stage, held));
        Assert.Null(await WaitingForAsync(stage, health));
        Assert.DoesNotContain("health records included", (await stage.Browser.OpenAsync("/webhooks")).Text, StringComparison.Ordinal);

        await SwitchAsync(stage, on: false);
        Assert.Null(await WaitingForAsync(stage, held));
    }

    [PostgresFact]
    public async Task FlagOn_WhileTheSignedManifestLacksAContextGroup_IsOff()
    {
        await using var stage = await ContextStageAsync();
        var (id, _) = await stage.CreatedAsync("activity", "location");
        await stage.UploadAsync(1, "location", LocationType);
        await SwitchAsync(stage, on: false);
        var steps = await stage.UploadAsync(1);
        await using (var writer = stage.Host.Contexts.For(stage.UserId))
        {
            await writer.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ContextDataEnabled, true));
        }

        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal(steps, Uuids(stage, 0));
        Assert.True(await SkippedThroughAsync(stage, id) > 0);
    }

    [PostgresFact]
    public async Task OnWhenTheBodyIsBuilt_OffBeforeItIsSent_SendsNothing_AndTheNextAttemptLeavesThemOut()
    {
        await using var stage = await ContextStageAsync();
        await stage.CreatedAsync("activity", "location");
        await stage.UploadAsync(1, "location", LocationType);
        var steps = await stage.UploadAsync(1);
        var head = await HeadAsync(stage);

        // Counting the attempt's bytes happens after the body is built and before the last check. The switch is no longer
        // on then: the newest phone manifest row is gone, so the stored head disagrees with its pin and nobody vouches for
        // it. The head is put back afterwards and the phone turns context data off.
        var offMidAttempt = $"""
            CREATE FUNCTION test_context_off() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER AS
              $$ BEGIN DELETE FROM phone_manifests WHERE user_id = '{stage.UserId}' AND counter = {head.Rows[^1].Counter}; RETURN NEW; END $$;
            CREATE TRIGGER test_context_off AFTER INSERT OR UPDATE ON webhook_usage FOR EACH ROW
              WHEN (NEW.meter = 'BytesPerDay') EXECUTE FUNCTION test_context_off();
            """;
        await AsSuperuserAsync(stage.Host, offMidAttempt);
        Assert.Equal(0, await stage.RunAsync());
        Assert.Empty(stage.Sender.Messages);

        await AsSuperuserAsync(stage.Host, "DROP TRIGGER test_context_off ON webhook_usage; DROP FUNCTION test_context_off();");
        await SetHeadAsync(stage, head);
        await SwitchAsync(stage, on: false);
        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal(steps, Uuids(stage, 0));
    }

    [PostgresFact]
    public async Task AHookDeletedMidAttempt_HasNoCut()
    {
        await using var stage = await ContextStageAsync();
        await using var context = stage.Host.Contexts.For(stage.UserId);

        Assert.Null(await WebhookContextCut.ReadAsync(context, Service<ManifestAnchors>(stage), stage.UserId, Guid.NewGuid(), CancellationToken.None));
    }

    [PostgresFact]
    public async Task TheMarkerIsUnderTheRowTag_ALocationChoiceChangeKeepsIt_AndAWriterWhoResetsItStopsTheHook()
    {
        await using var stage = await ContextStageAsync();
        var (id, _) = await stage.CreatedAsync("activity", "location");
        await stage.UploadAsync(1, "location", LocationType);
        await SwitchAsync(stage, on: false);
        await stage.RunAsync();
        Assert.True(await SkippedThroughAsync(stage, id) > 0);

        // A phone-keyed hook gets no new secret, so the re-tag on a new secret is not reachable here; a narrower location
        // choice leaves the marker as it is.
        using (var narrowed = await stage.Browser.PostAsync($"/account/webhooks/{id}/location-events", new { locationEvents = new[] { "visit" }, collectMinutes = 0 }))
        {
            Assert.Equal(System.Net.HttpStatusCode.NoContent, narrowed.StatusCode);
        }

        var steps = await stage.UploadAsync(1);
        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal(steps, Uuids(stage, 0));

        await using (var writer = stage.Host.Contexts.For(stage.UserId))
        {
            await writer.Webhooks.ExecuteUpdateAsync(u => u.SetProperty(h => h.ContextSkippedThrough, 0L));
        }

        await SwitchAsync(stage, on: true);
        await stage.UploadAsync(1);
        Assert.Equal(0, await stage.RunAsync());
        Assert.Single(stage.Sender.Messages);
    }

    private static async Task<string?> WaitingForAsync(WebhookStage stage, Guid id) =>
        (await ListedAsync(stage.Browser)).EnumerateArray().Single(h => h.GetProperty("id").GetGuid() == id).GetProperty("waitingFor").GetString();

    private static T Service<T>(WebhookStage stage)
        where T : notnull => stage.Host.Factory.Services.GetRequiredService<T>();
}
