// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VitalStream.Core.Data;

/// <summary>Registers the data layer.</summary>
public static class VitalStreamDataExtensions
{
    /// <summary>Name of the connection string in configuration (<c>ConnectionStrings:VitalStream</c>).</summary>
    public const string ConnectionStringName = "VitalStream";

    /// <summary>
    /// Adds the context and its factory against an external PostgreSQL server. Migrations are not applied here: the app's
    /// database role is not meant to change the schema.
    /// </summary>
    public static IServiceCollection AddVitalStreamData(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Configure ConnectionStrings:{ConnectionStringName} (environment variable " +
                $"ConnectionStrings__{ConnectionStringName}), for example from an existing secret. There is no default.");
        }

        services.TryAddScoped<ICurrentUser, AnonymousUser>();

        // Scoped, so that a context created by the factory sees the user of the current request or circuit.
        services.AddDbContextFactory<VitalStreamDbContext>(
            options => options.UseVitalStreamPostgres(connectionString),
            ServiceLifetime.Scoped);
        services.TryAddScoped<BoundContextFactory>();

        return services;
    }
}
