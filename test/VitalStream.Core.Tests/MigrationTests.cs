// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace VitalStream.Core.Tests;

[Trait("Db", "Postgres")]
public sealed class MigrationTests
{
    [PostgresFact]
    public async Task Migrations_CanBeRevertedAndAppliedAgain()
    {
        using var database = PostgresTestDatabase.Create();
        await using var context = database.CreateContext(null);
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync(Migration.InitialDatabase);
        await migrator.MigrateAsync();

        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
    }
}
