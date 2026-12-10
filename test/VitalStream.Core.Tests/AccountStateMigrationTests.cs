// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Tests;

/// <summary>The account state column: every account made before it is set up already.</summary>
[Trait("Db", "Postgres")]
public sealed class AccountStateMigrationTests
{
    private const string Before = "20261209120428_HistoryRetirements";

    [PostgresFact]
    public async Task ExistingAccounts_AreReady_AndNewOnesTooUnlessSaidOtherwise()
    {
        using var database = PostgresTestDatabase.Create();
        var existing = Guid.NewGuid();
        await using (var context = database.CreateContext(null))
        {
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync(Before);
            await context.Database.ExecuteSqlAsync(
                $"INSERT INTO users (id, name, is_owner, created_at, key_epoch, manifest_counter) VALUES ({existing}, 'synthetic', false, now(), 0, 0)");
            await migrator.MigrateAsync();
        }

        var made = new SyntheticAccount();
        await made.SaveAsync(database);
        await using var read = database.CreateContext(null);
        var states = await read.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Id == existing || u.Id == made.User.Id)
            .Select(u => u.AccountState)
            .ToListAsync();

        Assert.Equal([AccountState.Ready, AccountState.Ready], states);
    }
}
