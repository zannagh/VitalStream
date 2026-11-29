// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace VitalStream.Core.Tests;

/// <summary>What the database allows a role that does not own the tables, as the application's role should be.</summary>
[Trait("Db", "Postgres")]
public sealed class AppRoleTests
{
    [PostgresFact]
    public async Task NormalWrites_Work_AndTheChangeFeedStillAdvances()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        using var role = new AppRole(accounts.Database);
        await using var context = await role.CreateContextAsync(accounts.Alice.User.Id);
        var sample = accounts.Alice.NewSample(Guid.NewGuid());
        context.Samples.Add(sample);
        await context.SaveChangesAsync();
        var inserted = sample.ChangeSeq;

        sample.DeletedAt = DateTimeOffset.UnixEpoch;
        await context.SaveChangesAsync();
        var deleted = sample.ChangeSeq;
        context.Samples.Remove(sample);
        await context.SaveChangesAsync();

        Assert.True(inserted > accounts.Alice.Sample.ChangeSeq);
        Assert.True(deleted > inserted);
    }

    [PostgresFact]
    public async Task TheAppRole_CanReadWhatTheChangeSequenceHandedOut()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        using var role = new AppRole(accounts.Database);
        await using var context = await role.CreateContextAsync(accounts.Alice.User.Id);

        var issued = await context.Database
            .SqlQuery<long?>($"SELECT pg_sequence_last_value('public.samples_change_seq') AS \"Value\"")
            .SingleAsync();

        Assert.True(issued >= accounts.Bob.Sample.ChangeSeq);
    }

    [PostgresTheory]
    [InlineData("ALTER TABLE samples DISABLE TRIGGER trg_samples_change_seq")]
    [InlineData("ALTER TABLE passkeys DISABLE TRIGGER ALL")]
    [InlineData("DROP TRIGGER trg_passkeys_owner ON passkeys")]
    [InlineData("SET session_replication_role = replica")]
    [InlineData("CREATE OR REPLACE FUNCTION public.vitalstream_reject_owner_change() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN NEW; END'")]
    [InlineData("SELECT setval('samples_change_seq', 1)")]
    [InlineData("ALTER SEQUENCE samples_change_seq RESTART")]
    public async Task TamperingWithTheGuards_IsDenied(string statement)
    {
        using var accounts = await TwoAccounts.CreateAsync();
        using var role = new AppRole(accounts.Database);
        await using var context = await role.CreateContextAsync(accounts.Alice.User.Id);

        var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync(statement));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }
}
