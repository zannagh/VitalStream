// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace VitalStream.Core.Data;

/// <summary>The one place that sets up the Postgres provider.</summary>
public static class VitalStreamPostgresOptions
{
    /// <summary>
    /// Uses PostgreSQL. Transient errors, deadlocks among them, are retried, so a transaction that the caller opens has to
    /// run inside <c>Database.CreateExecutionStrategy().ExecuteAsync</c>. Error details are switched off whatever the
    /// connection string says: Postgres error details quote row values, which must not reach logs or error responses. EF's
    /// sensitive data logging stays at its default, off.
    /// </summary>
    public static DbContextOptionsBuilder UseVitalStreamPostgres(this DbContextOptionsBuilder options, string connectionString)
    {
        var safe = new NpgsqlConnectionStringBuilder(connectionString) { IncludeErrorDetail = false };
        return options.UseNpgsql(safe.ConnectionString, postgres => postgres.EnableRetryOnFailure());
    }
}
