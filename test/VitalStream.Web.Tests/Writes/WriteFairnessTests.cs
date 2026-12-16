// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>One consumer cannot bury the owner in prompts: fetches are shared out between consumers, and the phone can mute one.</summary>
[Trait("Db", "Postgres")]
public sealed class WriteFairnessTests
{
    [PostgresFact]
    public async Task Fetch_SharesOutWritesRoundRobinBetweenConsumers()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (busyId, busy) = await flows.ConsumerAsync(["body"]);
        var (quietId, quiet) = await flows.ConsumerAsync(["body"]);
        using var a = busy;
        using var b = quiet;
        (await PostAsync(busy, Request("b0", BodyMass, flows.NowUs, 70, "kg"))).EnsureSuccessStatusCode();
        await CopiesAsync(flows, busyId, 30);
        host.Clock.Now += TimeSpan.FromSeconds(1);
        for (var i = 0; i < 3; i++)
        {
            (await PostAsync(quiet, Request("q" + i, BodyMass, flows.NowUs, 70, "kg"))).EnsureSuccessStatusCode();
        }

        var fetched = await flows.FetchAsync();

        Assert.Equal(WriteLeases.MaxPerFetch, fetched.Count);
        Assert.Equal(3, fetched.Count(w => w.GetProperty("credentialId").GetGuid() == quietId));
        Assert.Equal([busyId, quietId], fetched.Take(2).Select(w => w.GetProperty("credentialId").GetGuid()));
    }

    [PostgresFact]
    public async Task MutedConsumer_LosesItsWaitingWrites_AndQueuesNoMore_UntilUnmuted()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        await using var stranger = await PhoneKeyedAsync(host);
        var (mutedId, muted) = await flows.ConsumerAsync(["body"]);
        var (_, other) = await flows.ConsumerAsync(["body"]);
        using var a = muted;
        using var b = other;
        var waiting = (await JsonAsync(await PostAsync(muted, Request("w", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        var path = "/sync/v1/consumers/" + mutedId + "/mute";

        using var foreign = await stranger.Phone.SendAsync(HttpMethod.Put, path);
        using var mute = await flows.Phone.SendAsync(HttpMethod.Put, path);
        using var refused = await PostAsync(muted, Request("x", BodyMass, flows.NowUs, 70, "kg"));
        using var others = await PostAsync(other, Request("o", BodyMass, flows.NowUs, 70, "kg"));
        var fetched = await flows.FetchAsync();
        using var unmute = await flows.Phone.SendAsync(HttpMethod.Delete, path);
        using var again = await PostAsync(muted, Request("y", BodyMass, flows.NowUs, 70, "kg"));

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, mute.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("The owner muted this consumer on the phone.", (await JsonAsync(refused)).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.Accepted, others.StatusCode);
        Assert.DoesNotContain(fetched, w => w.GetProperty("credentialId").GetGuid() == mutedId);
        Assert.Equal(HttpStatusCode.NoContent, unmute.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, again.StatusCode);
        var row = await flows.RowAsync(waiting);
        Assert.Equal(WriteStatus.Rejected, row.Status);
        Assert.Equal(WriteRejection.Muted, row.Rejection);
    }

    private static async Task CopiesAsync(WriteFlows flows, Guid credentialId, int count)
    {
        await using var context = flows.Host.Contexts.For(flows.UserId);
        var t = await context.WriteQueue.AsNoTracking().FirstAsync(w => w.CredentialId == credentialId);
        context.WriteQueue.AddRange(Enumerable.Range(0, count).Select(i => new QueuedWrite
        {
            Id = Guid.NewGuid(), UserId = t.UserId, DeviceId = t.DeviceId, CredentialId = t.CredentialId, IdempotencyKey = "c" + i,
            Operation = t.Operation, Type = t.Type, Tier = t.Tier, Confirmation = t.Confirmation, Status = WriteStatus.Pending,
            HpkeEnc = t.HpkeEnc, PayloadCiphertext = t.PayloadCiphertext, PayloadHash = t.PayloadHash, Signature = t.Signature,
            RequestMac = t.RequestMac, CreatedAt = t.CreatedAt.AddMilliseconds(i + 1), ExpiresAt = t.ExpiresAt,
        }));
        await context.SaveChangesAsync();
    }
}
