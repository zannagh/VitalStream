// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Web.Hosting;

namespace VitalStream.Web.Security;

/// <summary>
/// Answers 400 unless the Host header names the host of the public origin, whatever the port. This stops DNS
/// rebinding. Health probes are exempt, because they address the container directly. Without a public origin, which
/// only Development allows, every host passes. The framework's AllowedHosts filter cannot exempt paths.
/// </summary>
public sealed class HostCheckMiddleware(RequestDelegate next, IOptions<HostingOptions> options)
{
    private readonly string? allowedHost =
        WebOrigin.TryNormalize(options.Value.PublicOrigin, out var origin) ? new Uri(origin).Host : null;

    public Task InvokeAsync(HttpContext context)
    {
        if (allowedHost is null ||
            HealthEndpoints.IsHealthPath(context.Request.Path) ||
            string.Equals(context.Request.Host.Host, allowedHost, StringComparison.OrdinalIgnoreCase))
        {
            return next(context);
        }

        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return Task.CompletedTask;
    }
}
