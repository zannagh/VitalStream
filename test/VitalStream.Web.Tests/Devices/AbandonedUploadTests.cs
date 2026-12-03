// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Core.Tests;
using VitalStream.Web.Sync;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>An upload the phone gave up on does not count against its next one, also while the server still finishes it.</summary>
[Trait("Db", "Postgres")]
public sealed class AbandonedUploadTests
{
    [PostgresFact]
    public async Task AnUploadGivenUpPastTheAccountLock_NoLongerCounts()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()]);
        using var owned = dataKey;
        var gate = host.Factory.Services.GetRequiredService<DeviceUploadGate>();

        // Holds the upload at its first statement after it took the account lock.
        await using var holder = host.Contexts.For(userId);
        await using var transaction = await holder.Database.BeginTransactionAsync();
        await holder.Database.ExecuteSqlRawAsync("LOCK TABLE upload_batches IN ACCESS EXCLUSIVE MODE");
        using var givingUp = new CancellationTokenSource();
        var upload = phone.SendAsync(HttpMethod.Post, "/sync/v1/batches", body: batch, cancellationToken: givingUp.Token);
        await UntilAsync(async () => await WaitingAsync(host, userId) > 0, TimeSpan.FromSeconds(20));

        await givingUp.CancelAsync();

        // Well before the held statement times out by itself, which would end the request and free its place anyway.
        await UntilAsync(() => Task.FromResult(IsFree(gate, phone.DeviceId)), TimeSpan.FromSeconds(10));
        Assert.Equal(1, await WaitingAsync(host, userId));
        await transaction.RollbackAsync();

        // The test server answers the caller only once the request has ended, and then with the cancellation or the reply.
        await Record.ExceptionAsync(() => upload);
        await UntilAsync(async () =>
        {
            await using var context = host.Contexts.For(userId);
            return await context.Samples.CountAsync() == 1;
        }, TimeSpan.FromSeconds(30));
    }

    // Both places can be taken (and are given back at once).
    private static bool IsFree(DeviceUploadGate gate, Guid deviceId)
    {
        using var first = gate.TryEnter(deviceId);
        using var second = gate.TryEnter(deviceId);
        return first is not null && second is not null;
    }

    private static async Task<int> WaitingAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return (await context.Database.SqlQuery<int>(
            $"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND query ILIKE '%upload_batches%' AND query NOT ILIKE '%pg_stat_activity%'")
            .ToListAsync()).Single();
    }

    private static async Task UntilAsync(Func<Task<bool>> holds, TimeSpan limit)
    {
        var waited = Stopwatch.StartNew();
        while (!await holds())
        {
            Assert.True(waited.Elapsed < limit, "it did not happen");
            await Task.Delay(50);
        }
    }
}
