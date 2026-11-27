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
            failures.Add("VitalStream:Hosting:TrustedProxies must list IP addresses or CIDR ranges narrower than /0.");
        }

        // The framework's own switch adds forwarded-header handling that this host does not control.
        if (string.Equals(configuration["ForwardedHeaders_Enabled"], "true", StringComparison.OrdinalIgnoreCase))
        {
            failures.Add("Unset ASPNETCORE_FORWARDEDHEADERS_ENABLED and use VitalStream:Hosting:TrustedProxies.");
        }

        ValidateOrigin(options.PublicOrigin, failures);
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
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
        else if (!isDevelopment && !origin.StartsWith("https://", StringComparison.Ordinal))
        {
            failures.Add("VitalStream:Hosting:PublicOrigin must use https.");
        }
    }
}
