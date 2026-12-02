// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Sync;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.UploadTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>Uploads do not queue without bound: a held account lock and a busy device are answered at once.</summary>
public sealed class UploadContentionTests
{
    [Fact]
    public void ADevice_HasAtMostTwoUploadsInFlight()
    {
        var gate = new DeviceUploadGate();
        var device = Guid.NewGuid();
        using var first = gate.TryEnter(device);
        var second = gate.TryEnter(device);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Null(gate.TryEnter(device));
        Assert.NotNull(gate.TryEnter(Guid.NewGuid()));
        second!.Dispose();
        second.Dispose();
        using var third = gate.TryEnter(device);
        Assert.NotNull(third);
        Assert.Null(gate.TryEnter(device));
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task TheLockWait_EndsOnceTheAccountLockIsHeld()
    {
        await using var host = Identity.IdentityHost.Start();
        var (userId, _, _) = await PairedAsync(host);
        await using var outer = host.Contexts.For(userId);
        var (before, after) = await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = host.Contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync();
            var before = await LockTimeoutAsync(context);
            await VitalStream.Authentication.Accounts.AccountLock.TakeWithinAsync(context, userId, TimeSpan.FromSeconds(5), CancellationToken.None);
            return (before, await LockTimeoutAsync(context));
        });

        Assert.Equal(before, after);
        Assert.NotEqual("5s", before);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task AHeldAccountLock_Gets503WithRetryAfter()
    {
        await using var host = Identity.IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()]);
        using var owned = dataKey;

        await using var holder = host.Contexts.For(userId);
        await using var transaction = await holder.Database.BeginTransactionAsync();
        await holder.Database.ExecuteSqlAsync($"SELECT 1 FROM users WHERE id = {userId} FOR UPDATE");

        using var busy = await PostAsync(phone, batch);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, busy.StatusCode);
        Assert.Equal("5", busy.Headers.GetValues("Retry-After").Single());
        await transaction.RollbackAsync();
        Assert.Equal(1, (await UploadAsync(phone, batch)).GetProperty("accepted").GetInt32());
    }

    private static async Task<string> LockTimeoutAsync(VitalStream.Core.Data.VitalStreamDbContext context) =>
        (await context.Database.SqlQuery<string>($"SELECT current_setting('lock_timeout') AS \"Value\"").ToListAsync()).Single();
}
