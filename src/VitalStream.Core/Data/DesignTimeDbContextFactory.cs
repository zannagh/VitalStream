// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace VitalStream.Core.Data;

/// <summary>
/// Used by <c>dotnet ef</c> only. Adding a migration needs no server; to run commands against one, set the environment
/// variable <c>ConnectionStrings__VitalStream</c>.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<VitalStreamDbContext>
{
    public VitalStreamDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable(
            $"ConnectionStrings__{VitalStreamDataExtensions.ConnectionStringName}");
        var options = new DbContextOptionsBuilder<VitalStreamDbContext>();
        options.UseVitalStreamPostgres(connectionString ?? "Host=localhost;Database=vitalstream");
        return new VitalStreamDbContext(options.Options, new AnonymousUser());
    }
}
