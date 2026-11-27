// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitalStream.Core.Data;

namespace VitalStream.Core.Tests;

/// <summary>
/// A throwaway role with only what the application needs: normal DML on the tables and USAGE on the sequence. It owns
/// nothing. Roles belong to the whole server, so disposing removes it again.
/// </summary>
public sealed class AppRole : IDisposable
{
    private readonly PostgresTestDatabase database;
    private readonly string name = "vitalstream_test_role_" + Guid.NewGuid().ToString("N");

    public AppRole(PostgresTestDatabase database)
    {
        this.database = database;
        Execute($"CREATE ROLE \"{name}\" NOLOGIN");
        Execute($"GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO \"{name}\"");
        Execute($"GRANT USAGE ON SEQUENCE samples_change_seq TO \"{name}\"");
    }

    /// <summary>A context whose connection stays open and acts as this role.</summary>
    public async Task<VitalStreamDbContext> CreateContextAsync(Guid userId)
    {
        var context = database.CreateContext(userId);
        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"SET ROLE \"{name}\"";
        await command.ExecuteNonQueryAsync();
        return context;
    }

    public void Dispose()
    {
        Execute($"DROP OWNED BY \"{name}\"");
        Execute($"DROP ROLE \"{name}\"");
    }

    private void Execute(string sql)
    {
        using var connection = new NpgsqlConnection(database.ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }
}
