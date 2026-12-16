// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using static VitalStream.Web.Tests.Webhooks.ContextFlows;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Which location records a hook sends: by type, in order, forward only, with deletions and the context switch as before.</summary>
[Trait("Db", "Postgres")]
public sealed class WebhookLocationEventsTests
{
    private const string VisitType = "VitalStreamContextVisit";

    private const string TrackType = "VitalStreamContextTrack";

    private const string WorkoutType = "VitalStreamContextWorkout";

    [PostgresTheory]
    [InlineData(null, "visit,move,workout")]
    [InlineData("visit", "visit")]
    [InlineData("track", "track")]
    [InlineData("workout", "workout")]
    [InlineData("visit,move,track", "visit,move,track")]
    [InlineData("visit,move,track,workout", "visit,move,track,workout")]
    public async Task EachChoice_SendsItsTypes_InTheOrderTheyWereStored(string? asked, string sent)
    {
        await using var stage = await ContextStageAsync();
        await CreateAsync(stage, asked?.Split(','));
        var stored = await UploadEachAsync(stage);

        Assert.Equal(1, await stage.RunAsync());

        Assert.Equal(sent.Split(',').Select(name => stored[name]), Uuids(stage, 0));
        Assert.Equal(0, await stage.RunAsync());
    }

    [PostgresFact]
    public async Task AHookFromBeforeWorkoutRecords_GetsNoneUntilItsOwnerAddsThem_ThenOnlyLaterOnes()
    {
        await using var stage = await ContextStageAsync();
        var id = await CreateAsync(stage, ["visit", "move"]);
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            // As the migration leaves every existing hook: no workout records.
            Assert.Null(await context.Webhooks.Where(h => h.Id == id).Select(h => h.WorkoutsAfter).SingleAsync());
        }

        var early = await stage.UploadAsync(1, "location", WorkoutType);
        Assert.Equal(0, await stage.RunAsync());
        Assert.Equal(HttpStatusCode.NoContent, await ChooseAsync(stage, id, ["visit", "move", "workout"]));
        var later = await stage.UploadAsync(1, "location", WorkoutType);

        Assert.Equal(1, await stage.RunAsync());

        Assert.Equal(later, Uuids(stage, 0));
        Assert.DoesNotContain(early[0], Uuids(stage, 0));
    }

    [PostgresFact]
    public async Task OnlyRecordsLeftOut_MoveTheCursorOn_WithoutAMessage()
    {
        await using var stage = await ContextStageAsync();
        var id = await CreateAsync(stage, ["visit"]);
        await stage.UploadAsync(3, "location", TrackType);

        Assert.Equal(0, await stage.RunAsync());

        Assert.Empty(stage.Sender.Messages);
        await using var context = stage.Host.Contexts.For(stage.UserId);
        Assert.Equal(await context.Samples.MaxAsync(s => s.ChangeSeq), await context.Webhooks.Where(h => h.Id == id).Select(h => h.Cursor).SingleAsync());
    }

    [PostgresFact]
    public async Task Widening_SendsOnlyLaterRecords_NotThosePassedOver_NotEvenAfterAResync()
    {
        await using var stage = await ContextStageAsync();
        var id = await CreateAsync(stage, null);
        var early = await stage.UploadAsync(1, "location", TrackType);
        Assert.Equal(0, await stage.RunAsync());

        Assert.Equal(HttpStatusCode.NoContent, await ChooseAsync(stage, id, ["visit", "move", "track"]));
        var later = await stage.UploadAsync(1, "location", TrackType);
        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal(later, Uuids(stage, 0));

        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.Webhooks.Where(h => h.Id == id)
                .ExecuteUpdateAsync(u => u.SetProperty(h => h.CaughtUpAt, stage.Host.Clock.GetUtcNow() - WebhookPolicy.ResyncAfter));
        }

        while (await stage.RunAsync() > 0)
        {
        }

        var sent = Enumerable.Range(0, stage.Sender.Messages.Count).Where(i => stage.Body(i).TryGetProperty("records", out _)).ToList();
        Assert.True(sent.Count >= 2);
        Assert.DoesNotContain(early[0], sent.SelectMany(i => Uuids(stage, i)));
        Assert.Contains(later[0], Uuids(stage, sent[^1]));
    }

    [PostgresFact]
    public async Task ADeliveryQueuedBeforeAChange_FollowsANarrowerChoice_ButNotAWiderOne()
    {
        await using var stage = await ContextStageAsync();
        var id = await CreateAsync(stage, ["visit", "track"]);
        var stored = await UploadEachAsync(stage);
        await QueueAsync(stage, id);
        Assert.Equal(HttpStatusCode.NoContent, await ChooseAsync(stage, id, ["visit", "move"]));

        Assert.Equal(1, await stage.RunAsync());

        Assert.Equal([stored["visit"]], Uuids(stage, 0));
    }

    [PostgresFact]
    public async Task DeletionsOfRecordsLeftOut_StillGo()
    {
        await using var stage = await ContextStageAsync();
        await CreateAsync(stage, ["visit"]);
        var tracks = await stage.UploadAsync(1, "location", TrackType);
        Assert.Equal(0, await stage.RunAsync());
        await DeleteStoredAsync(stage);

        Assert.Equal(1, await stage.RunAsync());

        var record = Assert.Single(stage.Body(0).GetProperty("records").EnumerateArray());
        Assert.Equal("deleted", record.GetProperty("change").GetString());
        Assert.Equal(tracks[0], record.GetProperty("uuid").GetGuid());
    }

    [PostgresFact]
    public async Task WhileContextDataIsOff_EveryUpdateSendsNoLocationRecord()
    {
        await using var stage = await ContextStageAsync();
        await CreateAsync(stage, ["visit", "move", "track"], "location", "activity");
        await UploadEachAsync(stage);
        await SwitchAsync(stage, on: false);
        var steps = await stage.UploadAsync(1);

        Assert.Equal(1, await stage.RunAsync());

        Assert.Equal(steps, Uuids(stage, 0));
    }

    [PostgresFact]
    public async Task ACollectWindow_HoldsTheMessage_UntilItsOldestRecordWaitedThatLong()
    {
        await using var stage = await ContextStageAsync();
        await CreateAsync(stage, ["visit", "move", "track"], collect: 10);
        var first = await stage.UploadAsync(1, "location", TrackType);
        stage.Host.Clock.Advance(TimeSpan.FromMinutes(6));
        var second = await stage.UploadAsync(1, "location", TrackType);
        Assert.Equal(0, await stage.RunAsync());

        stage.Host.Clock.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(1, await stage.RunAsync());

        Assert.Equal(first.Concat(second), Uuids(stage, 0));
    }

    [PostgresFact]
    public async Task AChoiceThatDoesNotFit_IsRefused_AndTheListShowsTheChoice()
    {
        await using var stage = await ContextStageAsync();
        Assert.Equal(HttpStatusCode.BadRequest, await CreateStatusAsync(stage, ["visit"], 10, "location"));
        Assert.Equal(HttpStatusCode.BadRequest, await CreateStatusAsync(stage, ["teleport"], 0, "location"));
        Assert.Equal(HttpStatusCode.BadRequest, await CreateStatusAsync(stage, ["visit"], 0, "activity"));
        Assert.Equal(HttpStatusCode.BadRequest, await CreateStatusAsync(stage, [], 0, "location"));
        var id = await CreateAsync(stage, ["visit", "move", "track"], collect: 30);
        Assert.Equal(HttpStatusCode.BadRequest, await ChooseAsync(stage, id, ["visit"], collect: 5));

        using var listed = await stage.Browser.GetAsync("/account/webhooks");
        var hook = (await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Single();

        Assert.Equal(["visit", "move", "track"], hook.GetProperty("locationEvents").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(30, hook.GetProperty("collectMinutes").GetInt32());
    }

    [PostgresFact]
    public async Task AManagementKey_ChoosesTheLocationRecords_OfAHookItMakes()
    {
        await using var stage = await ContextStageAsync();
        var (_, key) = await ManagementFlows.KeyAsync(stage.Browser, ["location"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var (credentialId, wraps) = await ManagementFlows.SealAsync(agent, ReceiverKey.Shared, "location");
        var body = new
        {
            name = "Synthetic hook", url = Url, publicKey = ReceiverKey.PublicText, groups = new[] { "location" }, credentialId, wraps,
            locationEvents = new[] { "track" },
        };

        var (status, made) = await ManagementFlows.SendAsync(agent, HttpMethod.Post, ManagementFlows.ApiPath, body);
        Assert.Equal(HttpStatusCode.OK, status);
        var (_, view) = await ManagementFlows.SendAsync(agent, HttpMethod.Get, ManagementFlows.ApiPath + "/" + made.GetProperty("id").GetGuid());

        Assert.Equal(["track"], view.GetProperty("locationEvents").EnumerateArray().Select(e => e.GetString()));
    }

    [PostgresFact]
    public async Task AChoiceChangedBetweenBodyAndSend_SendsNothing_AndTheNextAttemptFollowsTheNewChoice()
    {
        await using var stage = await ContextStageAsync();
        await CreateAsync(stage, ["visit", "move", "track"]);
        var stored = await UploadEachAsync(stage);

        // Counting the attempt's bytes comes after the body is built and before the last check: the choice narrows then.
        const string narrowMidAttempt = """
            CREATE FUNCTION test_narrow() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER AS
              $$ BEGIN UPDATE webhooks SET tracks_after = NULL; RETURN NEW; END $$;
            CREATE TRIGGER test_narrow AFTER INSERT OR UPDATE ON webhook_usage FOR EACH ROW
              WHEN (NEW.meter = 'BytesPerDay') EXECUTE FUNCTION test_narrow();
            """;
        await AsSuperuserAsync(stage.Host, narrowMidAttempt);
        Assert.Equal(0, await stage.RunAsync());
        Assert.Empty(stage.Sender.Messages);

        await AsSuperuserAsync(stage.Host, "DROP TRIGGER test_narrow ON webhook_usage; DROP FUNCTION test_narrow();");
        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal([stored["visit"], stored["move"]], Uuids(stage, 0));
    }

    [PostgresFact]
    public async Task AddingAType_NeedsARecentPassphrase_LeavingOneOutDoesNot()
    {
        await using var stage = await ContextStageAsync();
        var id = await CreateAsync(stage, ["visit", "move"]);
        stage.Host.Clock.Advance(TimeSpan.FromMinutes(11));

        Assert.Equal(HttpStatusCode.Forbidden, await ChooseAsync(stage, id, ["visit", "move", "track"]));
        Assert.Equal(HttpStatusCode.NoContent, await ChooseAsync(stage, id, ["visit"]));
        Assert.Equal(HttpStatusCode.Forbidden, await ChooseAsync(stage, id, ["visit", "move"]));
    }

    [PostgresFact]
    public async Task AHookWithoutTheLocationGroup_HasNoChoiceToChange()
    {
        await using var stage = await ContextStageAsync();
        var id = await CreateAsync(stage, null, "activity");

        Assert.Equal(HttpStatusCode.BadRequest, await ChooseAsync(stage, id, ["visit"]));
    }

    [PostgresFact]
    public async Task TheChangeForm_OffersTheCurrentChoiceAndWindow_AlsoWhenTheyAreNoPreset()
    {
        await using var stage = await ContextStageAsync();
        var id = await CreateAsync(stage, ["move", "track"], collect: 7);

        using var page = await stage.Browser.GetAsync($"/webhooks?location={id}");
        var html = await page.Content.ReadAsStringAsync();

        Assert.Contains("<option value=\"move,track\" selected", html, StringComparison.Ordinal);
        Assert.Contains("As now: move, track", html, StringComparison.Ordinal);
        Assert.Contains("<option value=\"7\" selected", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ALocationTypeNoChoiceNames_IsNotSent_ButItsDeletionIs()
    {
        var webhook = new Webhook { Url = Url, SealedSigningKey = [], VisitsAfter = 0, MovesAfter = 0, TracksAfter = 0 };
        static ReadRow Row(bool deleted) =>
            new(Guid.NewGuid(), "VitalStreamContextFuture", TypeGroup.Location, 0, 0, Guid.Empty, 1, Guid.Empty, 10, deleted, 5);

        Assert.False(WebhookLocationEvents.Goes(webhook, Row(deleted: false)));
        Assert.True(WebhookLocationEvents.Goes(webhook, Row(deleted: true)));
    }

    private static async Task<Guid> CreateAsync(WebhookStage stage, string[]? events, params string[] groups) =>
        await CreateAsync(stage, events, 0, groups);

    private static async Task<Guid> CreateAsync(WebhookStage stage, string[]? events, int collect, params string[] groups)
    {
        using var response = await stage.Browser.PostAsync("/account/webhooks", Request(events, collect, groups));
        var (id, secret) = await IssuedAsync(response);
        await stage.GrantAsync(CredentialId(secret), groups.Length == 0 ? ["location"] : groups);
        return id;
    }

    private static async Task<HttpStatusCode> CreateStatusAsync(WebhookStage stage, string[] events, int collect, string group)
    {
        using var response = await stage.Browser.PostAsync("/account/webhooks", Request(events, collect, [group]));
        return response.StatusCode;
    }

    private static object Request(string[]? events, int collect, string[] groups)
    {
        string[] chosen = groups.Length == 0 ? ["location"] : groups;
        return new
        {
            name = "Synthetic hook", url = Url, publicKey = ReceiverKey.PublicText, groups = chosen, confirmedGroups = chosen,
            locationEvents = events, collectMinutes = collect,
        };
    }

    private static async Task<HttpStatusCode> ChooseAsync(WebhookStage stage, Guid id, string[] events, int collect = 0)
    {
        using var response = await stage.Browser.PostAsync($"/account/webhooks/{id}/location-events", new { locationEvents = events, collectMinutes = collect });
        return response.StatusCode;
    }

    // One visit, one move and one track point, stored in that order.
    private static async Task<Dictionary<string, Guid>> UploadEachAsync(WebhookStage stage) => new()
    {
        ["visit"] = (await stage.UploadAsync(1, "location", VisitType))[0],
        ["move"] = (await stage.UploadAsync(1, "location", LocationType))[0],
        ["track"] = (await stage.UploadAsync(1, "location", TrackType))[0],
        ["workout"] = (await stage.UploadAsync(1, "location", WorkoutType))[0],
    };

    private static async Task QueueAsync(WebhookStage stage, Guid webhookId)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var webhook = await context.Webhooks.AsNoTracking().SingleAsync(h => h.Id == webhookId);
        context.WebhookDeliveries.Add(new WebhookDelivery
        {
            Id = Guid.NewGuid(),
            UserId = stage.UserId,
            WebhookId = webhookId,
            Event = WebhookEvent.Records,
            AfterSeq = Math.Max(webhook.Cursor, webhook.StartSeq),
            ThroughSeq = await context.Samples.MaxAsync(s => s.ChangeSeq),
            CreatedAt = stage.Host.Clock.GetUtcNow(),
        });
        await context.SaveChangesAsync();
    }
}
