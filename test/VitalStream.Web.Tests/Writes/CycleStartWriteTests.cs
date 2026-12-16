// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>Only a menstrual-flow write carries <c>cycleStart</c>; on a phone-keyed account, whose write clients never write it, no payload does.</summary>
[Trait("Db", "Postgres")]
public sealed class CycleStartWriteTests
{
    [PostgresFact]
    public async Task OtherTypes_HaveNoCycleStartInThePayload()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;

        using var response = await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg"));

        var payload = flows.Open(await flows.RowAsync((await JsonAsync(response)).GetProperty("id").GetGuid()));
        Assert.False(payload.TryGetProperty("cycleStart", out _));
    }
}
