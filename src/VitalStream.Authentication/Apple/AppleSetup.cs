// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Apple.KeyRing;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passkeys;

namespace VitalStream.Authentication.Apple;

/// <summary>Registers Sign in with Apple. The services exist either way; the web endpoints are mapped only when it is enabled.</summary>
public static class AppleSetup
{
    /// <summary>Responses from Apple (keys, tokens) are small; a larger one is refused.</summary>
    public const int MaxResponseBytes = 64 * 1024;

    public static void AddVitalStreamApple(this IServiceCollection services)
    {
        services.AddOptions<AppleOptions>().BindConfiguration(AppleOptions.SectionName);
        services.AddOptions<AppleSecrets>().Configure<IConfiguration>(AppleSecrets.Read).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AppleSecrets>, AppleSecretsValidation>();
        services.AddHttpClient(AppleUrls.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.MaxResponseContentBufferSize = MaxResponseBytes;
        });

        services.AddSingleton<AppleKeySet>();
        services.AddSingleton<AppleTokenValidator>();
        services.AddSingleton<AppleClientSecret>();
        services.AddSingleton<AppleTokenClient>();
        services.AddSingleton(provider => new AppleKeyRing(
            provider.GetRequiredService<IOptions<AppleOptions>>().Value.KeyRingDirectory,
            provider.GetRequiredService<InstanceKeys>().Pepper));
        services.AddSingleton(provider => new AppleFlowSealer(
            provider.GetRequiredService<AppleKeyRing>().Provider.CreateProtector(AppleFlowSealer.Purpose),
            provider.GetRequiredService<SpentCeremonies>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(provider => new AppleAppNonces(
            new EphemeralDataProtectionProvider().CreateProtector(AppleAppNonces.Purpose),
            provider.GetRequiredService<SpentCeremonies>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<AppleAccounts>();
        services.AddScoped<AppleSignIn>();
        services.AddSingleton<AppleNotifications>();
    }
}
