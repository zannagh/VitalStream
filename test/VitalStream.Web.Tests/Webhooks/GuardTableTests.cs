// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>
/// Every webhook operation against every bad state. An operation that gives something must be refused; one that takes away
/// may succeed, but then the webhook is finished, also after its genuine rows are put back. Nothing in a bad state sends
/// records or gets a group key it did not have. The states are dealt out to <see cref="Parts"/> classes, which the test
/// runner can run side by side: the table is the slowest part of the suite.
/// </summary>
public abstract class GuardTableTests
{
    private const int Parts = 3;

    private static readonly string[] Gives = ["roll", "roll-new-key", "resume", "redeliver", "ping", "agent-roll", "agent-resume", "agent-redeliver", "agent-ping", "agent-list", "agent-log"];

    private static readonly string[] Takes = ["pause", "delete", "delete-leaked", "agent-pause", "agent-delete", "revoke-key", "revoke-key-leaked"];

    // What is right although the state is not Healthy, with why.
    private static readonly Dictionary<(GuardState, string), bool> Allowed = new()
    {
        // The owner replaces the leaked public key; nothing the leaked key chose is left.
        [(GuardState.Leaked, "roll-new-key")] = true,

        // Nobody asked to stop this webhook and its key is genuine; the swapped row stops the deliveries.
        [(GuardState.Swapped, "key-change")] = true,

        // A pause stops records only: the key is sound, the owner may resume, and a ping carries no records.
        [(GuardState.Paused, "roll")] = true,
        [(GuardState.Paused, "roll-new-key")] = true,
        [(GuardState.Paused, "resume")] = true,
        [(GuardState.Paused, "ping")] = true,
        [(GuardState.Paused, "key-change")] = true,
        [(GuardState.Paused, "agent-roll")] = true,
        [(GuardState.Paused, "agent-ping")] = true,
        [(GuardState.Paused, "agent-list")] = true,
        [(GuardState.Paused, "agent-log")] = true,
    };

    /// <summary>The states of one part; together the parts hold every state there is.</summary>
    protected static TheoryData<GuardState> StatesOfPart(int part) =>
        new(Enum.GetValues<GuardState>().Where((_, index) => index % Parts == part).ToArray());

    protected static async Task AssertHoldsAsync(GuardState state)
    {
        // What must be refused changes nothing, so those operations share a host, and so does waiting for a delivery.
        var refused = Gives.Where(o => !IsAllowed(state, o)).ToArray();
        var groups = new List<string[]> { refused.Length > 0 ? ["deliver", .. refused] : ["deliver"] };
        groups.AddRange(Gives.Except(refused).Concat(Takes).Append("key-change").Select(o => new[] { o }));
        var wrong = new List<string>();
        foreach (var operations in groups)
        {
            wrong.AddRange(await RunAsync(state, operations));
        }

        Assert.True(wrong.Count == 0, state + "\n" + string.Join('\n', wrong));
    }

    private static bool IsAllowed(GuardState state, string operation) => state == GuardState.Healthy || Allowed.GetValueOrDefault((state, operation));

    private static async Task<List<string>> RunAsync(GuardState state, string[] operations)
    {
        await using var stage = await WebhookStage.StartAsync();
        using var agent = new SyntheticConsumer(stage.Host, (await KeyAsync(stage.Browser, ["activity", "vitals"])).Key);
        var (leakable, leakableKey) = await KeyAsync(stage.Browser, ["activity"]);
        using var leakableAgent = new SyntheticConsumer(stage.Host, leakableKey);

        // The agent keeps a body sealed while everything was fine, since a lost anchor refuses it the keys too.
        var agentBody = await ReissueAsync(agent, ["activity"]);
        var subject = await GuardCase.MakeAsync(stage, state, agent, leakable, leakableAgent);
        if (state is not (GuardState.LostAnchor or GuardState.Healthy))
        {
            agentBody = await ReissueAsync(agent, ["activity"]);
        }

        var delivered = await SeedDeliveryAsync(stage, subject);
        var wrong = new List<string>();
        foreach (var operation in operations)
        {
            if (await CellAsync(stage, agent, subject, state, operation, delivered, agentBody) is { } problem)
            {
                wrong.Add($"{operation}: {problem}");
            }
        }

        return wrong;
    }

    // Null when the cell holds.
    private static async Task<string?> CellAsync(
        WebhookStage stage, SyntheticConsumer agent, GuardCase subject, GuardState state, string operation, Guid delivered, object agentBody)
    {
        stage.Sender.Messages.Clear();
        var before = await WrapsAsync(stage, subject);
        var epochs = await EpochsAsync(stage);
        var status = await AskAsync(stage, agent, subject, operation, delivered, agentBody);
        await stage.RunAsync();
        var allowed = IsAllowed(state, operation);
        var ok = (int)status is >= 200 and < 300;
        if (Gives.Contains(operation) && ok != allowed)
        {
            return $"answered {(int)status}";
        }

        var sent = stage.Sender.Messages.Any(m => m.Event == "records");
        var mayReceive = state == GuardState.Healthy || (state == GuardState.Leaked && operation == "roll-new-key") || (state == GuardState.Paused && operation == "resume");
        if (sent && !mayReceive)
        {
            return "records were sent";
        }

        if (state == GuardState.Healthy && operation == "deliver" && !sent)
        {
            return "nothing was sent";
        }

        if ((await WrapsAsync(stage, subject)).Except(before).Any() && !allowed)
        {
            return "a group key was sealed to it";
        }

        // Every group a key of this webhook ever had is changed once it is deleted as leaked.
        TypeGroup[] had = state == GuardState.FewerGroups ? [TypeGroup.Activity, TypeGroup.Vitals] : [TypeGroup.Activity];
        if (operation == "delete-leaked" && ok)
        {
            var after = await EpochsAsync(stage);
            if (had.Any(g => after[g] <= epochs[g]))
            {
                return "deleted as leaked, but a group kept its key";
            }
        }

        return Takes.Contains(operation) && ok && operation is not ("pause" or "agent-pause") ? await ReviveAsync(stage, subject) : null;
    }

    // After a deletion or revocation that said it worked, the genuine rows come back.
    private static async Task<string?> ReviveAsync(WebhookStage stage, GuardCase subject)
    {
        await subject.PutBackAsync();
        File.Delete(stage.Host.AnchorFile + ".lost");
        var before = await WrapsAsync(stage, subject);
        stage.Sender.Messages.Clear();
        await stage.UploadAsync(1);
        await stage.RunAsync();
        if (stage.Sender.Messages.Count > 0)
        {
            return "put back after a success, it delivers";
        }

        await stage.Browser.PostAsync("/account/groups/activity/rotate");
        if ((await WrapsAsync(stage, subject)).Except(before).Any())
        {
            return "put back after a success, it got the next group key";
        }

        return (await stage.Browser.PostAsync($"/account/webhooks/{subject.Hook}/rotate", new { })).IsSuccessStatusCode ? "put back after a success, it can be rolled" : null;
    }

    private static async Task<HttpStatusCode> AskAsync(WebhookStage stage, SyntheticConsumer agent, GuardCase subject, string operation, Guid delivered, object agentBody)
    {
        var mine = $"/account/webhooks/{subject.Hook}/";
        var theirs = $"{ApiPath}/{subject.Hook}/";
        try
        {
            switch (operation)
            {
                case "roll":
                    return await PostAsync(stage, mine + "rotate", new { });
                case "roll-new-key":
                    return await PostAsync(stage, mine + "rotate", new { publicKey = new ReceiverKey().Text });
                case "redeliver":
                    return await PostAsync(stage, mine + $"deliveries/{delivered}/redeliver", new { });
                case "pause" or "resume" or "ping":
                    return await PostAsync(stage, mine + operation, new { });
                case "delete" or "delete-leaked":
                    return await PostAsync(stage, mine + "delete", new { reason = operation == "delete" ? "routine" : "leaked" });
                case "revoke-key" or "revoke-key-leaked":
                    return (await CredentialFlows.RevokeAsync(stage.Browser, subject.Key.Credential.Id, operation == "revoke-key" ? "routine" : "leaked")).StatusCode;
                case "key-change":
                    return await PostAsync(stage, "/account/groups/activity/rotate", new { });
                case "deliver":
                    return HttpStatusCode.OK;
                case "agent-roll":
                    return (await SendAsync(agent, HttpMethod.Post, theirs + "rotate", agentBody)).Status;
                case "agent-redeliver":
                    return (await SendAsync(agent, HttpMethod.Post, theirs + $"deliveries/{delivered}/redeliver")).Status;
                case "agent-delete":
                    return (await SendAsync(agent, HttpMethod.Delete, theirs[..^1])).Status;
                case "agent-list":
                    return (await SendAsync(agent, HttpMethod.Get, theirs[..^1])).Status;
                case "agent-log":
                    return (await SendAsync(agent, HttpMethod.Get, theirs + "deliveries")).Status;
                default:
                    return (await SendAsync(agent, HttpMethod.Post, theirs + operation["agent-".Length..])).Status;
            }
        }
        catch (Exception exception) when (exception is not Xunit.Sdk.XunitException)
        {
            return HttpStatusCode.InternalServerError;
        }
    }

    private static async Task<HttpStatusCode> PostAsync(WebhookStage stage, string path, object body)
    {
        using var response = await stage.Browser.PostAsync(path, body);
        return response.StatusCode;
    }

    // A finished delivery to send again, and a new record that waits.
    private static async Task<Guid> SeedDeliveryAsync(WebhookStage stage, GuardCase subject)
    {
        var id = Guid.NewGuid();
        var last = subject.Row.StartSeq;
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            context.WebhookDeliveries.Add(new WebhookDelivery
            {
                Id = id, UserId = stage.UserId, WebhookId = subject.Hook, Event = WebhookEvent.Records, Status = WebhookDeliveryStatus.Delivered,
                AfterSeq = last, ThroughSeq = long.MaxValue, Attempts = 1, CreatedAt = stage.Host.Clock.Now, LastAttemptAt = stage.Host.Clock.Now,
            });
            await context.SaveChangesAsync();
        }

        await stage.UploadAsync(1);
        return id;
    }

    private static async Task<Dictionary<TypeGroup, int>> EpochsAsync(WebhookStage stage)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        return await context.GroupKeys.GroupBy(g => g.Group).Select(g => new { g.Key, Epoch = g.Max(k => k.GroupEpoch) }).ToDictionaryAsync(g => g.Key, g => g.Epoch);
    }

    // The wraps of any credential that the webhook's (former) receiver can open.
    private static async Task<List<Guid>> WrapsAsync(WebhookStage stage, GuardCase subject)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var managers = (await context.ApiCredentials.AsNoTracking().Select(c => new { c.Id, Managing = c.Scopes.Contains("manage:webhooks") }).ToListAsync())
            .Where(c => c.Managing).Select(c => c.Id).ToHashSet();
        var opened = new List<Guid>();
        foreach (var wrap in await context.KeyWraps.AsNoTracking().Where(w => w.CredentialId != null).ToListAsync())
        {
            if (managers.Contains(wrap.CredentialId!.Value))
            {
                continue;
            }

            try
            {
                using var key = subject.Receiver.Open(wrap);
                opened.Add(wrap.Id);
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                // Another receiver's.
            }
        }

        return opened;
    }
}
