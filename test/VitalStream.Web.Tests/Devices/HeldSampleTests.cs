// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Tests;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.UploadTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>Samples the account already holds cost budget, and their list is not kept. All samples are made up.</summary>
[Trait("Db", "Postgres")]
public sealed class HeldSampleTests
{
    [PostgresFact]
    public async Task HeldSamples_CountAgainstTheDailyBudget()
    {
        await using var host = Identity.IdentityHost.Start(("VitalStream:Uploads:DeviceDailySamples", "3"));
        var (userId, _, phone) = await PairedAsync(host);
        Guid[] uuids = [Guid.NewGuid(), Guid.NewGuid()];
        await UploadAsync(phone, await SealAsync(host, userId, uuids));

        // The same two samples again: nothing is stored, but the device has sent 4 of its 3 today.
        using var refused = await PostAsync(phone, await SealAsync(host, userId, uuids));
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        await using var context = host.Contexts.For(userId);
        Assert.Equal(2L, (await context.UploadDays.AsNoTracking().SingleAsync()).Samples);
    }

    [PostgresFact]
    public async Task TheRejectedListIsNotKept_AndARetryGetsItAgain()
    {
        await using var host = Identity.IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var held = Guid.NewGuid();
        await UploadAsync(phone, await SealAsync(host, userId, [held]));
        var batch = await SealAsync(host, userId, [held, Guid.NewGuid()]);

        var first = await UploadAsync(phone, batch);
        var again = await UploadAsync(phone, batch);

        foreach (var answer in new[] { first, again })
        {
            Assert.Equal(1, answer.GetProperty("accepted").GetInt32());
            Assert.Equal([held], answer.GetProperty("rejected").EnumerateArray().Select(e => e.GetGuid()));
        }

        await using var context = host.Contexts.For(userId);
        Assert.All(await context.UploadBatches.AsNoTracking().ToListAsync(), b => Assert.Empty(b.RejectedUuids));
        Assert.Equal(3L, (await context.UploadDays.AsNoTracking().SingleAsync()).Samples);
    }

    [PostgresFact]
    public async Task BatchResults_AreDroppedAfterTheirRetention()
    {
        await using var host = Identity.IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        await UploadAsync(phone, await SealAsync(host, userId, [Guid.NewGuid()]));

        host.Clock.Advance(BatchUploads.ResultRetention + TimeSpan.FromMinutes(1));
        await host.Factory.Services.GetServices<IHostedService>().OfType<DeletedSamplePurge>().Single().PurgeOnceAsync(CancellationToken.None);

        await using var context = host.Contexts.For(userId);
        Assert.Empty(await context.UploadBatches.AsNoTracking().ToListAsync());
        Assert.Equal(1, await context.Samples.CountAsync());
    }

    private static async Task<BatchUpload> SealAsync(Identity.IdentityHost host, Guid userId, Guid[] uuids)
    {
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, uuids);
        dataKey.Dispose();
        return batch;
    }
}
