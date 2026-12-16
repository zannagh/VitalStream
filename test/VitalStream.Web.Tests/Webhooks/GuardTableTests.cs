// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>
/// The owner's and a management key's webhook operations against every bad state a phone-keyed hook can reach. An operation
/// that gives something must be refused; one that takes away may succeed, but a deleted or revoked hook stays finished after
/// its genuine rows, its key and the phone's grant are put back. Nothing in a bad state sends records.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class GuardTableTests
{
    private static readonly string[] Gives = ["redeliver", "ping", "agent-redeliver", "agent-ping", "agent-list", "agent-log"];

    private static readonly string[] Takes = ["pause", "delete", "revoke-key", "agent-pause", "agent-delete"];

    // A pause stops records only: a ping carries none, and the key may still list and read.
    private static readonly string[] AllowedWhenPaused = ["ping", "agent-ping", "agent-list", "agent-log"];

    public static TheoryData<GuardState> States => new(
        GuardState.Healthy, GuardState.PutBack, GuardState.Swapped, GuardState.Revoked, GuardState.Paused, GuardState.LostAnchor, GuardState.BadScopes);

    [PostgresTheory]
    [MemberData(nameof(States))]
    public async Task EveryOperation_InThisState(GuardState state)
    {
        // What must be refused changes nothing, so those operations share a host, and so does waiting for a delivery.
        var refused = Gives.Where(o => !IsAllowed(state, o)).ToArray();
        List<string[]> groups = [["deliver", .. refused]];
        groups.AddRange(Gives.Except(refused).Concat(Takes).Select(o => new[] { o }));
        var wrong = new List<string>();
        foreach (var operations in groups)
        {
            wrong.AddRange(await RunAsync(state, operations));
        }

        Assert.True(wrong.Count == 0, state + "\n" + string.Join('\n', wrong));
    }

    private static bool IsAllowed(GuardState state, string operation) =>
        state == GuardState.Healthy || (state == GuardState.Paused && AllowedWhenPaused.Contains(operation));

    private static async Task<List<string>> RunAsync(GuardState state, string[] operations)
    {
        await using var stage = await WebhookStage.StartAsync();

        // Made while everything is fine: a lost anchor refuses new keys too.
        using var agent = new SyntheticConsumer(stage.Host, (await KeyAsync(stage.Browser, ["activity"])).Key);
        var subject = await PhoneGuardCase.MakeAsync(stage, state);
        var delivered = await SeedDeliveryAsync(stage, subject);
        var wrong = new List<string>();
        foreach (var operation in operations)
        {
            if (await CellAsync(stage, agent, subject, state, operation, delivered) is { } problem)
            {
                wrong.Add($"{operation}: {problem}");
            }
        }

        return wrong;
    }

    // Null when the cell holds.
    private static async Task<string?> CellAsync(WebhookStage stage, SyntheticConsumer agent, PhoneGuardCase subject, GuardState state, string operation, Guid delivered)
    {
        stage.Sender.Messages.Clear();
        var status = await AskAsync(stage, agent, subject, operation, delivered);
        await stage.RunAsync();
        var ok = (int)status is >= 200 and < 300;
        if (Gives.Contains(operation) && ok != IsAllowed(state, operation))
        {
            return $"answered {(int)status}";
        }

        var sent = SentRecords(stage, subject.Hook);
        if (sent && state != GuardState.Healthy)
        {
            return "records were sent";
        }

        if (state == GuardState.Healthy && operation == "deliver" && !sent)
        {
            return "nothing was sent";
        }

        return Takes.Contains(operation) && ok && operation is not ("pause" or "agent-pause") ? await ReviveAsync(stage, subject) : null;
    }

    // After a deletion or revocation that said it worked, the genuine rows and the phone's grant come back.
    private static async Task<string?> ReviveAsync(WebhookStage stage, PhoneGuardCase subject)
    {
        await subject.PutBackAsync();
        File.Delete(stage.Host.AnchorFile + ".lost");
        stage.Sender.Messages.Clear();
        await stage.UploadAsync(1);
        await stage.RunAsync();
        return stage.Sender.Messages.Count > 0 || SentRecords(stage, subject.Hook) ? "put back after a success, it delivers" : null;
    }

    // Records sent for this hook; a swapped hook's other hook delivers its own.
    private static bool SentRecords(WebhookStage stage, Guid hook) =>
        stage.Sender.Messages.Select((m, i) => (m.Event, Index: i))
            .Any(m => m.Event == "records" && stage.Body(m.Index).GetProperty("webhookId").GetGuid() == hook);

    private static async Task<HttpStatusCode> AskAsync(WebhookStage stage, SyntheticConsumer agent, PhoneGuardCase subject, string operation, Guid delivered)
    {
        var theirs = $"{ApiPath}/{subject.Hook}";
        try
        {
            switch (operation)
            {
                case "deliver":
                    return HttpStatusCode.OK;
                case "revoke-key":
                    return (await CredentialFlows.RevokeAsync(stage.Browser, subject.CredentialId)).StatusCode;
                case "agent-redeliver":
                    return (await SendAsync(agent, HttpMethod.Post, $"{theirs}/deliveries/{delivered}/redeliver")).Status;
                case "agent-delete":
                    return (await SendAsync(agent, HttpMethod.Delete, theirs)).Status;
                case "agent-list":
                    return (await SendAsync(agent, HttpMethod.Get, theirs)).Status;
                case "agent-log":
                    return (await SendAsync(agent, HttpMethod.Get, theirs + "/deliveries")).Status;
                case "agent-ping" or "agent-pause":
                    return (await SendAsync(agent, HttpMethod.Post, $"{theirs}/{operation["agent-".Length..]}")).Status;
                default:
                    return await OwnerAsync(stage, subject.Hook, operation, delivered);
            }
        }
        catch (Exception exception) when (exception is not Xunit.Sdk.XunitException)
        {
            return HttpStatusCode.InternalServerError;
        }
    }

    private static async Task<HttpStatusCode> OwnerAsync(WebhookStage stage, Guid hook, string operation, Guid delivered)
    {
        var mine = $"/account/webhooks/{hook}/";
        var path = operation == "redeliver" ? mine + $"deliveries/{delivered}/redeliver" : mine + operation;
        using var response = await stage.Browser.PostAsync(path, operation == "delete" ? new { reason = "routine" } : new { });
        return response.StatusCode;
    }

    // A finished delivery to send again, and a new record that waits.
    private static async Task<Guid> SeedDeliveryAsync(WebhookStage stage, PhoneGuardCase subject)
    {
        var id = Guid.NewGuid();
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            context.WebhookDeliveries.Add(new WebhookDelivery
            {
                Id = id, UserId = stage.UserId, WebhookId = subject.Hook, Event = WebhookEvent.Records, Status = WebhookDeliveryStatus.Delivered,
                AfterSeq = subject.Row.StartSeq, ThroughSeq = long.MaxValue, Attempts = 1, CreatedAt = stage.Host.Clock.Now, LastAttemptAt = stage.Host.Clock.Now,
            });
            await context.SaveChangesAsync();
        }

        await stage.UploadAsync(1);
        return id;
    }
}
