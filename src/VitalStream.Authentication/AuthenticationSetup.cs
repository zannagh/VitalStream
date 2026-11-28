// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;

namespace VitalStream.Authentication;

/// <summary>Registers sessions and the instance claim.</summary>
public static class AuthenticationSetup
{
    /// <summary>
    /// Adds the services. The signed-in user of a request (<see cref="RequestUser"/>) replaces the anonymous
    /// <see cref="ICurrentUser"/>, so every database context follows the session.
    /// </summary>
    public static IServiceCollection AddVitalStreamAuthentication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<RequestUser>();
        services.Replace(ServiceDescriptor.Scoped<ICurrentUser>(provider => provider.GetRequiredService<RequestUser>()));
        services.AddScoped<SessionStore>();
        services.AddHostedService<ExpiredRowPurge>();

        services.AddScoped<SetupTokens>();
        services.AddOptions<SetupOptions>().BindConfiguration(SetupOptions.SectionName);
        services.AddHostedService<SetupTokenIssuer>();
        return services;
    }
}
