// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary><c>POST /api/v1/writes</c>: what is queued, for which phone, sealed and signed how.</summary>
[Trait("Db", "Postgres")]
public sealed class WriteQueueTests
{
    [PostgresFact]
    public async Task StandardWrite_IsSealedToThePhone_SignedWithTheQueueKey_AndNeedsFirstUseConfirmation()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (credentialId, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var start = flows.NowUs - 60_000_000;

        using var response = await PostAsync(consumer, Request("k1", BodyMass, start, 70.5, "kg"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var view = await JsonAsync(response);
        Assert.Equal("Pending", view.GetProperty("status").GetString());
        Assert.Equal("standard", view.GetProperty("tier").GetString());
        var row = await flows.RowAsync(view.GetProperty("id").GetGuid());
        Assert.Equal(flows.Phone.DeviceId, row.DeviceId);
        Assert.Equal(credentialId, row.CredentialId);
        Assert.Equal(ConfirmationMode.FirstUse, row.Confirmation);
        Assert.Equal(WriteTier.Standard, row.Tier);
        Assert.True(Signing(host).Verify(row));
        var payload = flows.Open(row);
        Assert.Equal(row.Id, payload.GetProperty("writeId").GetGuid());
        Assert.Equal(BodyMass, payload.GetProperty("type").GetString());
        Assert.Equal(70.5, payload.GetProperty("value").GetDouble());
        Assert.Equal("kg", payload.GetProperty("unit").GetString());
        Assert.Equal(start, payload.GetProperty("startUs").GetInt64());
        Assert.Equal("Synthetic consumer", payload.GetProperty("consumer").GetString());
        Assert.Equal(credentialId, payload.GetProperty("credentialId").GetGuid());
    }

    [PostgresFact]
    public async Task AfterAnAppliedWrite_TheSameTypeIsAutomatic_ButRestrictedTypesAlwaysNeedConfirmation()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body", Glucose], consent: [Glucose]);
        using var owned = consumer;
        var start = flows.NowUs - 60_000_000;
        var first = (await JsonAsync(await PostAsync(consumer, Request("a", BodyMass, start, 70, "kg")))).GetProperty("id").GetGuid();
        var sugar = (await JsonAsync(await PostAsync(consumer, Request("g1", Glucose, start, 100, "mg/dL")))).GetProperty("id").GetGuid();
        await SetStatusAsync(flows, first, WriteStatus.Applied);
        await SetStatusAsync(flows, sugar, WriteStatus.Applied);

        var second = await flows.RowAsync((await JsonAsync(await PostAsync(consumer, Request("b", BodyMass, start, 71, "kg")))).GetProperty("id").GetGuid());
        var sugarAgain = await flows.RowAsync((await JsonAsync(await PostAsync(consumer, Request("g2", Glucose, start, 101, "mg/dL")))).GetProperty("id").GetGuid());

        Assert.Equal(ConfirmationMode.Auto, second.Confirmation);
        Assert.Equal(WriteTier.Restricted, sugarAgain.Tier);
        Assert.Equal(ConfirmationMode.Every, sugarAgain.Confirmation);
        Assert.True(Signing(host).Verify(sugarAgain));
    }

    [PostgresFact]
    public async Task SameIdempotencyKey_ReturnsTheSameWrite_OrConflictsForADifferentRequest()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var body = Request("same", BodyMass, flows.NowUs, 70, "kg");

        using var first = await PostAsync(consumer, body);
        using var again = await PostAsync(consumer, body);
        using var different = await PostAsync(consumer, Request("same", BodyMass, flows.NowUs, 71, "kg"));

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal((await JsonAsync(first)).GetProperty("id").GetGuid(), (await JsonAsync(again)).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);
        await using var context = host.Contexts.For(flows.UserId);
        Assert.Equal(1, await context.WriteQueue.CountAsync());
    }

    [PostgresFact]
    public async Task WithoutAnActivePhone_NothingIsQueued()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host, pairPhone: false);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;

        using var response = await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [PostgresFact]
    public async Task WritesGoToTheNewestActivePhone_NeverToOneWaitingForReconfirmation()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        host.Clock.Now += TimeSpan.FromMinutes(1);
        using var newer = await Devices.SyntheticPhone.PairAsync(host, flows.Browser);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var toNewer = (await JsonAsync(await PostAsync(consumer, Request("1", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Devices.Where(d => d.Id == newer.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, true));
        }

        var toOlder = (await JsonAsync(await PostAsync(consumer, Request("2", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();

        Assert.Equal(newer.DeviceId, (await flows.RowAsync(toNewer)).DeviceId);
        Assert.Equal(flows.Phone.DeviceId, (await flows.RowAsync(toOlder)).DeviceId);
    }

    [PostgresFact]
    public async Task PerMinuteLimit_AnswersTooManyRequests()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        for (var i = 0; i < Limits.IdentityLimiters.CredentialWritesPerMinute; i++)
        {
            using var accepted = await PostAsync(consumer, Request("n" + i, BodyMass, flows.NowUs, 70, "kg"));
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        }

        using var refused = await PostAsync(consumer, Request("over", BodyMass, flows.NowUs, 70, "kg"));

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
    }

    [PostgresFact]
    public async Task DailyBudget_IsCountedInTheDatabase()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        using (var seed = await PostAsync(consumer, Request("seed", BodyMass, flows.NowUs, 70, "kg")))
        {
            seed.EnsureSuccessStatusCode();
        }

        await using (var context = host.Contexts.For(flows.UserId))
        {
            var template = await context.WriteQueue.AsNoTracking().SingleAsync();
            template.Status = WriteStatus.Expired;
            context.WriteQueue.AddRange(Enumerable.Range(1, WritePolicy.WritesPerDay - 1).Select(i => Copy(template, "filler" + i)));
            await context.SaveChangesAsync();
        }

        using var refused = await PostAsync(consumer, Request("over", BodyMass, flows.NowUs, 70, "kg"));

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
    }

    [PostgresFact]
    public async Task PendingWrites_AreCappedPerCredential_RestrictedOnesTighter()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body", Glucose], consent: [Glucose]);
        var (_, other) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        using var second = other;
        for (var i = 0; i < WritePolicy.MaxPendingRestricted; i++)
        {
            using var accepted = await PostAsync(consumer, Request("g" + i, Glucose, flows.NowUs, 100, "mg/dL"));
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        }

        using var sixth = await PostAsync(consumer, Request("g-over", Glucose, flows.NowUs, 100, "mg/dL"));
        using var standard = await PostAsync(consumer, Request("s", BodyMass, flows.NowUs, 70, "kg"));
        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, standard.StatusCode);

        await using (var context = host.Contexts.For(flows.UserId))
        {
            var template = await context.WriteQueue.AsNoTracking().FirstAsync(w => w.Type == BodyMass);
            context.WriteQueue.AddRange(Enumerable.Range(0, WritePolicy.MaxPending - WritePolicy.MaxPendingRestricted - 1).Select(i => Copy(template, "p" + i)));
            await context.SaveChangesAsync();
        }

        using var full = await PostAsync(consumer, Request("full", BodyMass, flows.NowUs, 70, "kg"));
        using var others = await PostAsync(other, Request("o", BodyMass, flows.NowUs, 70, "kg"));
        Assert.Equal(HttpStatusCode.TooManyRequests, full.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, others.StatusCode);
    }

    internal static WriteSigning Signing(IdentityHost host) => host.Factory.Services.GetRequiredService<WriteSigning>();

    internal static async Task SetStatusAsync(WriteFlows flows, Guid id, WriteStatus status)
    {
        await using var context = flows.Host.Contexts.For(flows.UserId);
        await context.WriteQueue.Where(w => w.Id == id).ExecuteUpdateAsync(u => u.SetProperty(w => w.Status, status));
    }

    private static QueuedWrite Copy(QueuedWrite w, string key) => new()
    {
        Id = Guid.NewGuid(), UserId = w.UserId, DeviceId = w.DeviceId, CredentialId = w.CredentialId, IdempotencyKey = key,
        Operation = w.Operation, Type = w.Type, Tier = w.Tier, Confirmation = w.Confirmation, Status = w.Status, HpkeEnc = w.HpkeEnc,
        PayloadCiphertext = w.PayloadCiphertext, PayloadHash = w.PayloadHash, Signature = w.Signature, RequestMac = w.RequestMac,
        CreatedAt = w.CreatedAt, ExpiresAt = w.ExpiresAt,
    };
}
