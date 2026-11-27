// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitalStream.Core.Data;

namespace VitalStream.Core.Tests;

/// <summary>
/// A throwaway database on a real PostgreSQL server (connection string in <c>VITALSTREAM_TEST_PG</c>). The first one
/// migrates a template with the real EF migrations, so the migration SQL runs too; every test then gets its own copy and
/// drops it again. Only ever creates and drops databases named <c>vitalstream_test_*</c>.
/// </summary>
public sealed class PostgresTestDatabase : IDisposable
{
    public const string EnvVar = "VITALSTREAM_TEST_PG";
    private const string Prefix = "vitalstream_test_";

    // Creating databases from one template cannot overlap (the template must be unused while it is copied).
    private static readonly object Gate = new();
    private static string? template;

    private readonly string name;

    private PostgresTestDatabase(string name)
    {
        this.name = name;
    }

    /// <summary>Gets why the Postgres tests are skipped, or null when they run.</summary>
    public static string? SkipReason => string.IsNullOrWhiteSpace(Server)
        ? $"No PostgreSQL server: set {EnvVar} to a connection string to run the Postgres tests."
        : null;

    public string ConnectionString => For(name);

    private static string? Server => Environment.GetEnvironmentVariable(EnvVar);

    /// <summary>A migrated database, copied from the template.</summary>
    public static PostgresTestDatabase Create()
    {
        lock (Gate)
        {
            template ??= MigratedTemplate();
            var name = Prefix + Guid.NewGuid().ToString("N");
            Admin($"CREATE DATABASE \"{name}\" TEMPLATE \"{template}\"");
            return new PostgresTestDatabase(name);
        }
    }

    /// <summary>A context over this database, bound to the given user (null: nobody signed in).</summary>
    public VitalStreamDbContext CreateContext(Guid? userId)
    {
        var options = new DbContextOptionsBuilder<VitalStreamDbContext>();
        options.UseVitalStreamPostgres(ConnectionString);
        return new VitalStreamDbContext(options.Options, new TestCurrentUser(userId));
    }

    /// <summary>
    /// A context without retries, for tests that open their own transaction or expect a lock timeout, which would otherwise
    /// be retried as a transient error.
    /// </summary>
    public VitalStreamDbContext CreateContextWithoutRetries(Guid? userId)
    {
        var options = new DbContextOptionsBuilder<VitalStreamDbContext>().UseNpgsql(ConnectionString);
        return new VitalStreamDbContext(options.Options, new TestCurrentUser(userId));
    }

    public void Dispose() => Drop(name);

    private static string MigratedTemplate()
    {
        var database = new PostgresTestDatabase(Prefix + "template_" + Guid.NewGuid().ToString("N"));
        Admin($"CREATE DATABASE \"{database.name}\"");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => database.Dispose();
        using var context = database.CreateContext(null);
        context.Database.Migrate();
        return database.name;
    }

    // No pooling: an idle pooled connection would block copying the template.
    private static string For(string database) =>
        new NpgsqlConnectionStringBuilder(Server) { Database = database, Pooling = false }.ConnectionString;

    private static void Drop(string database) => Admin($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");

    private static void Admin(string sql)
    {
        if (!sql.Contains(Prefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Refusing to touch a database that is not a VitalStream test database.");
        }

        using var connection = new NpgsqlConnection(For("postgres"));
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }
}
