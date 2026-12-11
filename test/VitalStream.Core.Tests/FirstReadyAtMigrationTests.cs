// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace VitalStream.Core.Tests;

/// <summary>The first-ready column: a ready account is ready since its creation, one still in setup never was.</summary>
[Trait("Db", "Postgres")]
public sealed class FirstReadyAtMigrationTests
{
    private const string Before = "20261211015325_AccountStateSince";

    [PostgresFact]
    public async Task ReadyAccounts_AreBackfilledFromTheirCreation_PendingOnesStayNull()
    {
        using var database = PostgresTestDatabase.Create();
        var (ready, pending) = (Guid.NewGuid(), Guid.NewGuid());
        var created = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        await using (var context = database.CreateContext(null))
        {
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync(Before);
            await context.Database.ExecuteSqlAsync(
                $"INSERT INTO users (id, name, is_owner, created_at, key_epoch, manifest_counter) VALUES ({ready}, 'synthetic', false, {created}, 0, 0)");
            await context.Database.ExecuteSqlAsync(
                $"INSERT INTO users (id, name, is_owner, created_at, key_epoch, manifest_counter, account_state) VALUES ({pending}, 'synthetic', false, {created}, 0, 0, 'AwaitingPhone')");
            await migrator.MigrateAsync();
        }

        await using var read = database.CreateContext(null);
        var rows = await read.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Id == ready || u.Id == pending)
            .ToDictionaryAsync(u => u.Id, u => u.FirstReadyAt);

        Assert.Equal(created, rows[ready]);
        Assert.Null(rows[pending]);
    }
}
