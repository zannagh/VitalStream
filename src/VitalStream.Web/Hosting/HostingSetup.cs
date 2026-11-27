// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Web.Configuration;

namespace VitalStream.Web.Hosting;

/// <summary>Server limits, validated settings and health checks.</summary>
public static class HostingSetup
{
    public const long MaxRequestBodyBytes = 2 * 1024 * 1024;

    public static void AddVitalStreamHosting(this WebApplicationBuilder builder)
    {
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = MaxRequestBodyBytes;
        });

        builder.Services.AddSingleton<IValidateOptions<HostingOptions>, HostingOptionsValidator>();
        builder.Services.AddOptions<HostingOptions>()
            .BindConfiguration(HostingOptions.SectionName)
            .ValidateOnStart();
        builder.Services.AddOptions<SignUpOptions>()
            .BindConfiguration(SignUpOptions.SectionName)
            .ValidateOnStart();
        builder.Services.AddHostedService<TransportGuard>();
        builder.Services.AddHealthChecks();
    }

    /// <summary>
    /// Added only when proxies are configured: with empty trust lists the forwarded-header middleware believes
    /// every sender.
    /// </summary>
    public static void UseVitalStreamForwardedHeaders(this WebApplication app)
    {
        var proxies = app.Services.GetRequiredService<IOptions<HostingOptions>>().Value.TrustedProxies;
        if (proxies.Count == 0)
        {
            return;
        }

        var options = new ForwardedHeadersOptions();
        TrustedProxySetup.Apply(options, proxies);
        app.UseForwardedHeaders(options);
    }
}
