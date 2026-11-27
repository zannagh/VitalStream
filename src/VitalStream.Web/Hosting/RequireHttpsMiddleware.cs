// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Hosting;

/// <summary>
/// Outside Development, answers plain HTTP with 403. It does not redirect: by then a secret would already have
/// crossed the network. Health probes inside the cluster are exempt.
/// </summary>
public sealed class RequireHttpsMiddleware(RequestDelegate next, IHostEnvironment environment)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (environment.IsDevelopment() ||
            context.Request.IsHttps ||
            HealthEndpoints.IsHealthPath(context.Request.Path))
        {
            return next(context);
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}
