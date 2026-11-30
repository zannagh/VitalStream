// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;

namespace VitalStream.Web.Hosting;

/// <summary>
/// <c>dotnet VitalStream.Web.dll migrate</c>: applies the pending EF Core migrations and exits, without starting the
/// host. It needs only <c>ConnectionStrings__VitalStream</c>, of a role that may change the schema. A failure ends the
/// process through <see cref="CrashExit"/>.
/// </summary>
public static class MigrateCommand
{
    public const string Name = "migrate";

    public static async Task RunAsync()
    {
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        var connectionString = configuration.GetConnectionString(VitalStreamDataExtensions.ConnectionStringName)
            ?? throw new InvalidOperationException("ConnectionStrings__VitalStream is not set.");
        var options = new DbContextOptionsBuilder<VitalStreamDbContext>();
        options.UseVitalStreamPostgres(connectionString);
        await using var context = new VitalStreamDbContext(options.Options, new AnonymousUser());

        // Building an index on a large table takes longer than the default timeout; the caller sets the deadline.
        context.Database.SetCommandTimeout(0);
        var pending = (await context.Database.GetPendingMigrationsAsync()).ToList();
        Console.WriteLine($"Applying {pending.Count} migration(s): {string.Join(", ", pending)}");
        await context.Database.MigrateAsync();
        Console.WriteLine("The database is up to date.");
    }
}
