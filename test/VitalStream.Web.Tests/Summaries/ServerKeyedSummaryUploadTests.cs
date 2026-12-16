// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.UploadTests;

namespace VitalStream.Web.Tests.Summaries;

/// <summary>
/// The phone's hourly summaries (docs/web-reading.md) are refused for an account whose phone does not hold its keys:
/// those accounts keep exactly the records they had. It creates a server-keyed account and goes with the server-keyed core.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedSummaryUploadTests
{
    [PostgresFact]
    public async Task AnAccountWhoseServerHoldsTheKeys_RefusesSummaries_AndStillTakesHealthData()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var (summary, summaryKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: "vitals", type: "VitalStreamSummaryVitals");
        using var ownedSummaryKey = summaryKey;
        var (heart, heartKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: "vitals", type: "HKQuantityTypeIdentifierHeartRate");
        using var ownedHeartKey = heartKey;

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostAsync(phone, summary)).StatusCode);
        Assert.Equal(1, (await UploadAsync(phone, heart)).GetProperty("accepted").GetInt32());

        await using var context = host.Contexts.For(userId);
        Assert.Equal(["HKQuantityTypeIdentifierHeartRate"], await context.Samples.Select(s => s.Type).ToListAsync());
    }
}
