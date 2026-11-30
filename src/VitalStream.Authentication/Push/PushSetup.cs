// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Push;

/// <summary>Registers the optional APNs hint. The services exist either way; with APNs off, nothing is ever sent.</summary>
public static class PushSetup
{
    /// <summary>APNs answers are tiny; a larger one is refused.</summary>
    public const int MaxResponseBytes = 4 * 1024;

    public static void AddVitalStreamPush(this IServiceCollection services)
    {
        services.AddOptions<ApnsOptions>().BindConfiguration(ApnsOptions.SectionName);
        services.AddOptions<ApnsSecrets>().Configure<IConfiguration>(ApnsSecrets.Read).ValidateOnStart();
        services.AddSingleton<IValidateOptions<ApnsSecrets>, ApnsSecretsValidation>();
        services.AddHttpClient(ApnsSender.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.MaxResponseContentBufferSize = MaxResponseBytes;
        });
        services.AddSingleton<ApnsToken>();
        services.TryAddSingleton<IPushHintSender, ApnsSender>();
        services.AddSingleton<PushHints>();
        services.AddSingleton<PushHintWorker>();
        services.AddHostedService(provider => provider.GetRequiredService<PushHintWorker>());
    }
}
