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
    public async Task RawInsertWithItsOwnPosition_IsOverwritten()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        var before = await ReadSeqAsync(context);
        var uuid = Guid.NewGuid();
        const long chosen = 900_000_000;

        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO samples (user_id, uuid, type, "group", start_us, end_us, source_id, payload_version, data_key_id,
                nonce, ciphertext, uploaded_by_device, uploaded_at, change_seq)
            SELECT user_id, {uuid}, type, "group", start_us, end_us, source_id, payload_version, data_key_id,
                nonce, ciphertext, uploaded_by_device, uploaded_at, {chosen}
            FROM samples WHERE user_id = {accounts.Alice.User.Id}
            """);

        var stored = await context.Samples.Where(s => s.Uuid == uuid).Select(s => s.ChangeSeq).SingleAsync();
        Assert.NotEqual(chosen, stored);
        Assert.InRange(stored, before + 1, chosen - 1);
    }

    [PostgresFact]
    public async Task ASecondWriterOfTheSameUser_WaitsForTheFirstToCommit()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var first = accounts.Database.CreateContextWithoutRetries(accounts.Alice.User.Id);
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
        await using var context = accounts.Database.CreateContextWithoutRetries(account.User.Id);
        await using var transaction = await context.Database.BeginTransactionAsync();
        await context.Database.ExecuteSqlAsync($"SET LOCAL lock_timeout = '500ms'");
        var sample = account.NewSample(Guid.NewGuid());
        context.Samples.Add(sample);
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return sample.ChangeSeq;
    }
}
