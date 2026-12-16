// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.UploadTests;

namespace VitalStream.Web.Tests.Summaries;

/// <summary>The phone's hourly summaries (docs/web-reading.md) are taken from an account whose phone holds its keys, beside its health data.</summary>
[Trait("Db", "Postgres")]
public sealed class SummaryUploadTests
{
    [PostgresFact]
    public async Task AnAccountWhosePhoneHoldsTheKeys_TakesSummaries_AndHealthData()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PhoneSetupFlows.PairedAsync(host);
        var (summary, summaryKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: "vitals", type: "VitalStreamSummaryVitals");
        using var ownedSummaryKey = summaryKey;
        var (heart, heartKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: "vitals", type: "HKQuantityTypeIdentifierHeartRate");
        using var ownedHeartKey = heartKey;

        Assert.Equal(1, (await UploadAsync(phone, summary)).GetProperty("accepted").GetInt32());
        Assert.Equal(1, (await UploadAsync(phone, heart)).GetProperty("accepted").GetInt32());

        await using var context = host.Contexts.For(userId);
        Assert.Equal(["HKQuantityTypeIdentifierHeartRate", "VitalStreamSummaryVitals"], await context.Samples.Select(s => s.Type).OrderBy(t => t).ToListAsync());
    }
}
