// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;

namespace VitalStream.Web.Hosting;

/// <summary>Stops the host from starting with settings that would weaken it.</summary>
public sealed class HostingOptionsValidator(IHostEnvironment environment, IConfiguration configuration)
    : IValidateOptions<HostingOptions>
{
    public ValidateOptionsResult Validate(string? name, HostingOptions options)
    {
        var failures = new List<string>();
        if (!options.TrustedProxies.All(TrustedProxySetup.IsValidEntry))
        {
            failures.Add(
                "VitalStream:Hosting:TrustedProxies must list proxy IP addresses, or private CIDR ranges of at most " +
                "/16 (IPv4) or /48 (IPv6). IPv4-mapped IPv6 forms are not accepted.");
        }

        // The framework's own switch adds forwarded-header handling that this host does not control.
        if (string.Equals(configuration["ForwardedHeaders_Enabled"], "true", StringComparison.OrdinalIgnoreCase))
        {
            failures.Add("Unset ASPNETCORE_FORWARDEDHEADERS_ENABLED and use VitalStream:Hosting:TrustedProxies.");
        }

        ValidateLimits(options, failures);
        ValidateOrigin(options.PublicOrigin, failures);
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateLimits(HostingOptions options, List<string> failures)
    {
        if (options.HealthPort is < 1 or > 65535)
        {
            failures.Add("VitalStream:Hosting:HealthPort must be a port number.");
        }

        if (options.MaxConcurrentConnections < 1 || options.MaxConcurrentUpgradedConnections < 1)
        {
            failures.Add("VitalStream:Hosting:MaxConcurrentConnections and ...UpgradedConnections must be positive.");
        }

        if (options.Replicas != 1)
        {
            failures.Add("VitalStream:Hosting:Replicas must be 1: rate limits and sign-in state are kept per process.");
        }
    }

    private void ValidateOrigin(string? value, List<string> failures)
    {
        var isDevelopment = environment.IsDevelopment();
        if (isDevelopment && string.IsNullOrEmpty(value))
        {
            return;
        }

        if (!WebOrigin.TryNormalize(value, out var origin))
        {
            failures.Add("VitalStream:Hosting:PublicOrigin must be set to scheme://host[:port] without a path.");
        }
        else if (isDevelopment == origin.StartsWith("https://", StringComparison.Ordinal))
        {
            // Development drops the transport rules, so a deployment must not run in it by accident.
            failures.Add(isDevelopment
                ? "An https VitalStream:Hosting:PublicOrigin is not allowed in the Development environment."
                : "VitalStream:Hosting:PublicOrigin must use https.");
        }
    }
}
