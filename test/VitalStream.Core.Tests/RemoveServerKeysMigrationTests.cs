// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Tests;

/// <summary>
/// Removing the server-keyed columns on a database as production holds it: phone-keyed accounts, a moved one with its
/// superseded manifest and old wrap rows, and a row still marked as server-keyed. Nothing fails, the rows stay, and the
/// migration can be reverted and applied again with them in place.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class RemoveServerKeysMigrationTests
{
    private const string Before = "20261211041147_FirstReadyAt";

    private static readonly DateTimeOffset Created = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    [PostgresFact]
    public async Task RowsOfEveryKind_SurviveTheMigration_AndItsRevert()
    {
        using var database = PostgresTestDatabase.Create();
        var (phone, moved, server) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using (var context = database.CreateContext(null))
        {
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync(Before);
            await SeedAsync(context, phone, moved, server);
            await migrator.MigrateAsync();
        }

        await AssertMigratedAsync(database, phone, moved, server);

        await using (var context = database.CreateContext(null))
        {
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync(Before);
            Assert.Equal(3, await CountAsync(context, "SELECT count(*) AS \"Value\" FROM users WHERE manifest IS NULL AND identity_public_key IS NULL"));
            Assert.Equal(3, await CountAsync(context, "SELECT count(*) AS \"Value\" FROM users WHERE NOT context_data_enabled"));
            await migrator.MigrateAsync();
        }

        await AssertMigratedAsync(database, phone, moved, server);
    }

    private static async Task SeedAsync(VitalStreamDbContext context, Guid phone, Guid moved, Guid server)
    {
        byte[] bytes = [1, 2, 3];
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO users (id, name, is_owner, created_at, key_epoch, manifest_counter, key_authority, phone_pin)
            VALUES ({phone}, 'phone', true, {Created}, 1, 0, 'Phone', {bytes})
            """);
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO users (id, name, is_owner, created_at, key_epoch, manifest_counter, key_authority, phone_pin,
                identity_public_key, wrapped_identity_key, superseded_manifest, superseded_at, context_data_enabled)
            VALUES ({moved}, 'moved', false, {Created}, 2, 5, 'Phone', {bytes}, {bytes}, {bytes}, {bytes}, {Created}, true)
            """);
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO users (id, name, is_owner, created_at, key_epoch, manifest_counter, key_authority, manifest)
            VALUES ({server}, 'server', false, {Created}, 1, 3, 'Server', {bytes})
            """);
        const string kdf = "{\"alg\":\"argon2id\"}";
        foreach (var kind in new[] { "Passphrase", "Recovery" })
        {
            await context.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO key_wraps (id, user_id, kind, key_epoch, kdf, pepper_id, salt, nonce, ciphertext)
                VALUES ({Guid.NewGuid()}, {moved}, {kind}, 1, CAST({kdf} AS jsonb), 'pepper-1', {bytes}, {bytes}, {bytes})
                """);
        }
    }

    private static async Task AssertMigratedAsync(PostgresTestDatabase database, Guid phone, Guid moved, Guid server)
    {
        await using var context = database.CreateContext(null);
        var users = await context.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Id == phone || u.Id == moved || u.Id == server)
            .ToDictionaryAsync(u => u.Id);

        Assert.Equal(3, users.Count);
        Assert.All(users.Values, u => Assert.Equal(KeyAuthority.Phone, u.KeyAuthority));
        Assert.NotNull(users[phone].PhonePin);
        Assert.NotNull(users[moved].SupersededManifest);
        Assert.Equal(Created, users[moved].SupersededAt);
        Assert.Equal(5, users[moved].ManifestCounter);
        Assert.Equal(0, await context.KeyWraps.IgnoreQueryFilters().CountAsync());
    }

    private static Task<int> CountAsync(VitalStreamDbContext context, string sql) =>
        context.Database.SqlQueryRaw<int>(sql).SingleAsync();
}
