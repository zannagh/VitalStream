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
/// superseded manifest and old wrap rows (a credential's wrap among them, with its group key and credential), and a row
/// still marked as server-keyed. Nothing fails, the rows stay, only the passphrase and recovery wraps go, and the migration
/// can be reverted and applied again with them in place.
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
        var (phone, moved, server, wrap) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using (var context = database.CreateContext(null))
        {
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync(Before);
            await SeedAsync(context, phone, moved, server);
            await SeedCredentialWrapAsync(context, moved, wrap);
            await migrator.MigrateAsync();
        }

        await AssertMigratedAsync(database, phone, moved, server, wrap);

        await using (var context = database.CreateContext(null))
        {
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync(Before);
            Assert.Equal(3, await CountAsync(context, "SELECT count(*)::int AS \"Value\" FROM users WHERE manifest IS NULL AND identity_public_key IS NULL"));
            Assert.Equal(3, await CountAsync(context, "SELECT count(*)::int AS \"Value\" FROM users WHERE NOT context_data_enabled"));
            Assert.Equal(1, await CountAsync(context, "SELECT count(*)::int AS \"Value\" FROM key_wraps WHERE pepper_id IS NULL"));

            // A row written by the older version after the revert is converted again.
            await context.Database.ExecuteSqlAsync($"UPDATE users SET key_authority = 'Server' WHERE id = {server}");
            await migrator.MigrateAsync();
        }

        await AssertMigratedAsync(database, phone, moved, server, wrap);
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

    // A credential of the moved account with a wrap of its activity group key, as the server wrote them before phone keys.
    private static async Task SeedCredentialWrapAsync(VitalStreamDbContext context, Guid moved, Guid wrap)
    {
        var credential = Guid.NewGuid();
        byte[] bytes = [4, 5, 6];
        string[] scopes = ["read:activity"];
        string[] networks = [];
        const string kdf = "{\"alg\":\"hkdf-sha256\"}";
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO group_keys (user_id, "group", group_epoch, public_key, wrapped_private_key)
            VALUES ({moved}, 'activity', 1, {bytes}, {bytes})
            """);
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO api_credentials (id, user_id, name, verifier, scopes, known_networks, created_at, expires_at, key_epoch, revoked_for_cause)
            VALUES ({credential}, {moved}, 'reader', {bytes}, {scopes}, {networks}, {Created}, {Created.AddDays(90)}, 1, false)
            """);
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO key_wraps (id, user_id, kind, "group", group_epoch, credential_id, key_epoch, kdf, pepper_id, nonce, ciphertext)
            VALUES ({wrap}, {moved}, 'Credential', 'activity', 1, {credential}, 1, CAST({kdf} AS jsonb), 'pepper-1', {bytes}, {bytes})
            """);
    }

    private static async Task AssertMigratedAsync(PostgresTestDatabase database, Guid phone, Guid moved, Guid server, Guid wrap)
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
        var wraps = await context.KeyWraps.IgnoreQueryFilters().AsNoTracking().ToListAsync();
        var left = Assert.Single(wraps);
        Assert.Equal((wrap, KeyWrapKind.Credential, moved), (left.Id, left.Kind, left.UserId));
        Assert.Equal((TypeGroup?)TypeGroup.Activity, left.Group);
    }

    private static Task<int> CountAsync(VitalStreamDbContext context, string sql) =>
        context.Database.SqlQueryRaw<int>(sql).SingleAsync();
}
