// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitalStream.Core.Data;

namespace VitalStream.Core.Tests;

/// <summary>The database backstop for writes that bypass the save guard.</summary>
[Trait("Db", "Postgres")]
public sealed class OwnerTriggerTests
{
    [PostgresFact]
    public async Task EveryTable_RejectsAnOwnerChangeInRawSql()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);

        foreach (var entityType in context.Model.GetEntityTypes())
        {
            var table = entityType.GetTableName()!;
            var ownerProperty = (string)entityType.FindAnnotation(OwnershipModel.OwnerAnnotation)!.Value!;
            var column = entityType.FindProperty(ownerProperty)!.GetColumnName();
            var sql = $"UPDATE \"{table}\" SET \"{column}\" = {{0}} WHERE \"{column}\" = {{1}}";

            var error = await Assert.ThrowsAsync<PostgresException>(
                () => context.Database.ExecuteSqlRawAsync(sql, accounts.Bob.User.Id, accounts.Alice.User.Id));

            Assert.True(error.SqlState == PostgresErrorCodes.RestrictViolation, $"{table}: {error.MessageText}");
        }
    }

    [PostgresFact]
    public async Task BulkUpdate_CannotGiveAwayARow()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var bobId = accounts.Bob.User.Id;
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => context.Passkeys.ExecuteUpdateAsync(s => s.SetProperty(p => p.UserId, bobId)));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, error.SqlState);
    }

    [PostgresFact]
    public async Task BulkUpdate_CannotTakeOverARow()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var aliceId = accounts.Alice.User.Id;
        await using var context = accounts.Database.CreateContext(aliceId);

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => context.OneTimeTokens.IgnoreQueryFilters()
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.UserId, aliceId)));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, error.SqlState);
    }

    [PostgresFact]
    public async Task WritingTheSameOwnerAgain_IsAllowed()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var aliceId = accounts.Alice.User.Id;
        await using var context = accounts.Database.CreateContext(aliceId);

        var updated = await context.Passkeys.ExecuteUpdateAsync(s => s.SetProperty(p => p.UserId, aliceId));

        Assert.Equal(1, updated);
    }
}
