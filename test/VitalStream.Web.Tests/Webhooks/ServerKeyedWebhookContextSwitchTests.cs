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
public sealed class ServerKeyedWebhookContextSwitchTests
{
    [PostgresFact]
    public async Task ARecordStoredAfterTheSwitchCameBackOn_IsNeverPassedOver_ByARangeChosenWhileItWasOff()
    {
        await using var stage = await ContextStageAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity", "location");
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
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var older = await ManifestAsync(stage);
        await SwitchAsync(stage, on: true);
        var current = await ManifestAsync(stage);
        var (held, _) = await CreatedAsync(stage.Browser, "activity", "location");
        await CreatedAsync(stage.Browser, "activity");
        var places = await stage.UploadAsync(1, "location", LocationType);
        var steps = await stage.UploadAsync(1);
        await SetManifestAsync(stage, older);

        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal(steps, Uuids(stage, 0));
        Assert.Equal(0, await SkippedThroughAsync(stage, held));

        await SetManifestAsync(stage, current);
        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal(places.Concat(steps).Order(), Uuids(stage, 1).Order());
    }

    [PostgresFact]
    public async Task AHookHeldForAnUnconfirmedSwitch_SaysSoToItsOwner_AndAHealthOnlyHookDoesNot()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var older = await ManifestAsync(stage);
        await SwitchAsync(stage, on: true);
        var current = await ManifestAsync(stage);
        var (held, _) = await CreatedAsync(stage.Browser, "activity", "location");
        var (health, _) = await CreatedAsync(stage.Browser, "activity");
        Assert.Null(await WaitingForAsync(stage, held));

        await SetManifestAsync(stage, older);
        Assert.Equal(WebhookView.ContextUnconfirmed, await WaitingForAsync(stage, held));
        Assert.Null(await WaitingForAsync(stage, health));
        Assert.Contains("health records included", (await stage.Browser.OpenAsync("/webhooks")).Text, StringComparison.Ordinal);

        await SetManifestAsync(stage, current);
        Assert.Null(await WaitingForAsync(stage, held));
        Assert.DoesNotContain("health records included", (await stage.Browser.OpenAsync("/webhooks")).Text, StringComparison.Ordinal);

        await SwitchAsync(stage, on: false);
        Assert.Null(await WaitingForAsync(stage, held));
    }

    [PostgresFact]
    public async Task FlagOn_WhileTheSignedManifestListsNoContextGroups_IsOff()
    {
        await using var stage = await ContextStageAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity", "location");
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
        await CreatedAsync(stage.Browser, "activity", "location");
        await stage.UploadAsync(1, "location", LocationType);
        var steps = await stage.UploadAsync(1);

        // Counting the attempt's bytes happens after the body is built and before the last check: the owner turns it off then.
        const string offMidAttempt = """
            CREATE FUNCTION test_context_off() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER AS
              $$ BEGIN UPDATE users SET context_data_enabled = false; RETURN NEW; END $$;
            CREATE TRIGGER test_context_off AFTER INSERT OR UPDATE ON webhook_usage FOR EACH ROW
              WHEN (NEW.meter = 'BytesPerDay') EXECUTE FUNCTION test_context_off();
            """;
        await AsSuperuserAsync(stage.Host, offMidAttempt);
        Assert.Equal(0, await stage.RunAsync());
        Assert.Empty(stage.Sender.Messages);

        await AsSuperuserAsync(stage.Host, "DROP TRIGGER test_context_off ON webhook_usage; DROP FUNCTION test_context_off();");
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
    public async Task TheMarkerIsUnderTheRowTag_ANewSecretKeepsIt_AndAWriterWhoResetsItStopsTheHook()
    {
        await using var stage = await ContextStageAsync();
        var (id, _) = await CreatedAsync(stage.Browser, "activity", "location");
        await stage.UploadAsync(1, "location", LocationType);
        await SwitchAsync(stage, on: false);
        await stage.RunAsync();
        Assert.True(await SkippedThroughAsync(stage, id) > 0);

        await RotatedAsync(stage.Browser, id);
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
