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

/// <summary>A request the phone gave up on does not count against its next one, also while the server still finishes it.</summary>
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

        await GiveUpWhileHeldAsync(host, userId, phone, ("upload_batches", "upload_batches"), "/sync/v1/batches", batch);

        await UntilAsync(async () => await SamplesAsync(host, userId, deleted: false) == 1, TimeSpan.FromSeconds(30));
    }

    [PostgresFact]
    public async Task ADeleteGivenUpPastTheAccountLock_NoLongerCounts()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var uuid = Guid.NewGuid();
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [uuid]);
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);

        await GiveUpWhileHeldAsync(host, userId, phone, ("samples", "uploaded_by_device"), "/sync/v1/deletes", new { uuids = new[] { uuid } });

        await UntilAsync(async () => await SamplesAsync(host, userId, deleted: true) == 1, TimeSpan.FromSeconds(30));
    }

    // Holds the request at its first statement on the table, which comes after it took the account lock, gives it up and
    // lets it go on. The statement is told from other waiting ones (a worker's, say) by a name in its text.
    private static async Task GiveUpWhileHeldAsync(
        IdentityHost host, Guid userId, SyntheticPhone phone, (string Table, string Named) held, string path, object body)
    {
        var gate = host.Factory.Services.GetRequiredService<DeviceUploadGate>();
        await using var holder = host.Contexts.For(userId);
        await using var transaction = await holder.Database.BeginTransactionAsync();
#pragma warning disable EF1002 // The table is this test's own.
        await holder.Database.ExecuteSqlRawAsync($"LOCK TABLE {held.Table} IN ACCESS EXCLUSIVE MODE");
#pragma warning restore EF1002
        using var givingUp = new CancellationTokenSource();
        var request = phone.SendAsync(HttpMethod.Post, path, body: body, cancellationToken: givingUp.Token);
        await UntilAsync(async () => await WaitingAsync(host, userId, held.Named) > 0, TimeSpan.FromSeconds(20));

        await givingUp.CancelAsync();

        // Well before the held statement times out by itself, which would end the request and free its place anyway.
        await UntilAsync(() => Task.FromResult(IsFree(gate, phone.DeviceId)), TimeSpan.FromSeconds(10));
        Assert.Equal(1, await WaitingAsync(host, userId, held.Named));
        await transaction.RollbackAsync();

        // The test server answers the caller only once the request has ended, and then with the cancellation or the reply.
        await Record.ExceptionAsync(() => request);
    }

    private static async Task<int> SamplesAsync(IdentityHost host, Guid userId, bool deleted)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Samples.CountAsync(s => (s.DeletedAt != null) == deleted);
    }

    // Both places can be taken (and are given back at once).
    private static bool IsFree(DeviceUploadGate gate, Guid deviceId)
    {
        using var first = gate.TryEnter(deviceId);
        using var second = gate.TryEnter(deviceId);
        return first is not null && second is not null;
    }

    private static async Task<int> WaitingAsync(IdentityHost host, Guid userId, string statement)
    {
        await using var context = host.Contexts.For(userId);
        var named = "%" + statement + "%";
        return (await context.Database.SqlQuery<int>(
            $"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND query ILIKE {named} AND query NOT ILIKE 'LOCK TABLE%' AND query NOT ILIKE '%pg_stat_activity%'")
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
