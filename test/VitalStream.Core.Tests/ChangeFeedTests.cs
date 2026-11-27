// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitalStream.Core.Data;

namespace VitalStream.Core.Tests;

[Trait("Db", "Postgres")]
public sealed class ChangeFeedTests
{
    [PostgresFact]
    public async Task InsertDeleteAndRestore_EachMoveTheSampleToTheEndOfTheFeed()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        var sample = accounts.Alice.NewSample(Guid.NewGuid());
        context.Samples.Add(sample);
        await context.SaveChangesAsync();
        var inserted = sample.ChangeSeq;

        sample.DeletedAt = DateTimeOffset.UnixEpoch;
        await context.SaveChangesAsync();
        var deleted = sample.ChangeSeq;

        sample.DeletedAt = null;
        await context.SaveChangesAsync();

        Assert.True(inserted > accounts.Alice.Sample.ChangeSeq);
        Assert.True(deleted > inserted);
        Assert.True(sample.ChangeSeq > deleted);
        Assert.Equal(sample.ChangeSeq, await context.Samples.MaxAsync(s => s.ChangeSeq));
    }

    [PostgresFact]
    public async Task BulkDelete_MovesTheSampleToo()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        var before = await ReadSeqAsync(context);

        await context.Samples.ExecuteUpdateAsync(s => s.SetProperty(x => x.DeletedAt, DateTimeOffset.UnixEpoch));

        Assert.True(await ReadSeqAsync(context) > before);
    }

    [PostgresFact]
    public async Task OtherChanges_AndValuesFromTheApplication_LeaveThePositionAlone()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        var before = await ReadSeqAsync(context);

        await context.Samples.ExecuteUpdateAsync(s => s.SetProperty(x => x.Ciphertext, (byte[]?)null));
        await context.Database.ExecuteSqlAsync($"UPDATE samples SET change_seq = 0");

        Assert.Equal(before, await ReadSeqAsync(context));
    }

    [PostgresFact]
    public async Task ASecondWriterOfTheSameUser_WaitsForTheFirstToCommit()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var first = accounts.Database.CreateContext(accounts.Alice.User.Id);
        await using var transaction = await first.Database.BeginTransactionAsync();
        var earlier = accounts.Alice.NewSample(Guid.NewGuid());
        first.Samples.Add(earlier);
        await first.SaveChangesAsync();

        var blocked = await Assert.ThrowsAnyAsync<Exception>(() => InsertWithoutWaitingAsync(accounts, accounts.Alice));
        await InsertWithoutWaitingAsync(accounts, accounts.Bob);
        await transaction.CommitAsync();
        var later = await InsertWithoutWaitingAsync(accounts, accounts.Alice);

        Assert.Equal(PostgresErrorCodes.LockNotAvailable, Assert.IsType<PostgresException>(blocked.GetBaseException()).SqlState);
        Assert.True(later > earlier.ChangeSeq);
    }

    private static Task<long> ReadSeqAsync(VitalStreamDbContext context) =>
        context.Samples.Select(s => s.ChangeSeq).SingleAsync();

    private static async Task<long> InsertWithoutWaitingAsync(TwoAccounts accounts, SyntheticAccount account)
    {
        await using var context = accounts.Database.CreateContext(account.User.Id);
        await using var transaction = await context.Database.BeginTransactionAsync();
        await context.Database.ExecuteSqlAsync($"SET LOCAL lock_timeout = '500ms'");
        var sample = account.NewSample(Guid.NewGuid());
        context.Samples.Add(sample);
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return sample.ChangeSeq;
    }
}
