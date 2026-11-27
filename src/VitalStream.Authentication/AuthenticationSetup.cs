// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;

namespace VitalStream.Authentication;

/// <summary>Registers sessions, passkeys and account creation.</summary>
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

        services.AddSingleton<SpentCeremonies>();
        services.AddSingleton(provider => new CeremonySealer(
            new EphemeralDataProtectionProvider().CreateProtector(CeremonySealer.Purpose),
            provider.GetRequiredService<SpentCeremonies>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IFido2>(provider => CreateFido2(provider.GetRequiredService<IOptions<PasskeyOptions>>().Value));
        services.AddScoped<PasskeyCeremonies>();

        services.AddScoped<AccountCreator>();
        services.AddScoped<Invites>();
        services.AddScoped<SetupTokens>();
        services.AddOptions<SetupOptions>().BindConfiguration(SetupOptions.SectionName);
        services.AddHostedService<SetupTokenIssuer>();
        return services;
    }

    // RP id = host of the public origin, and that origin is the only one accepted. Without an origin, nothing verifies.
    private static Fido2 CreateFido2(PasskeyOptions options)
    {
        var origin = options.Origin is null ? null : new Uri(options.Origin);
        return new Fido2(new Fido2Configuration
        {
            RPID = origin?.Host ?? "invalid",
            RPName = "VitalStream",
            Origins = origin is null ? new HashSet<string>() : new HashSet<string>(StringComparer.Ordinal) { options.Origin! },
            Timeout = (uint)CeremonySealer.Lifetime.TotalMilliseconds,
        });
    }
}
