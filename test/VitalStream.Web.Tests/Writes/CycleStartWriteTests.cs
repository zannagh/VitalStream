// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>A menstrual-flow write carries <c>cycleStart</c> to the phone, sealed. All values are made up.</summary>
[Trait("Db", "Postgres")]
public sealed class CycleStartWriteTests
{
    private const string Flow = "HKCategoryTypeIdentifierMenstrualFlow";

    [PostgresFact]
    public async Task CycleStart_ReachesThePhoneInTheSealedPayload_AndIsPartOfTheRequest()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync([Flow], consent: [Flow]);
        using var owned = consumer;
        var start = flows.NowUs - 60_000_000;
        object Body(bool? cycleStart) => new { idempotencyKey = "c", type = Flow, startUs = start, endUs = start, value = 2, cycleStart };

        using var without = await PostAsync(consumer, Body(null));
        using var first = await PostAsync(consumer, Body(false));
        using var again = await PostAsync(consumer, Body(false));
        using var different = await PostAsync(consumer, Body(true));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, without.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);
        var payload = flows.Open(await flows.RowAsync((await JsonAsync(first)).GetProperty("id").GetGuid()));
        Assert.Equal(0, payload.GetProperty("cycleStart").GetInt32());

        // Both answers seal to the same length, so the stored size says nothing about which it was.
        using var starting = await PostAsync(consumer, new { idempotencyKey = "d", type = Flow, startUs = start, endUs = start, value = 2, cycleStart = true });
        var other = flows.Open(await flows.RowAsync((await JsonAsync(starting)).GetProperty("id").GetGuid()));
        Assert.Equal(1, other.GetProperty("cycleStart").GetInt32());
        Assert.Equal(payload.GetRawText().Length, other.GetRawText().Length);
    }

    [PostgresFact]
    public async Task OtherTypes_HaveNoCycleStartInThePayload()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;

        using var response = await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg"));

        var payload = flows.Open(await flows.RowAsync((await JsonAsync(response)).GetProperty("id").GetGuid()));
        Assert.False(payload.TryGetProperty("cycleStart", out _));
    }
}
