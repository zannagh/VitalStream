// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;

namespace VitalStream.Web.Hosting;

/// <summary>
/// Answers 404 for internal endpoints reached on another port. It looks at the port the connection arrived on, not
/// at the Host header, which the caller writes. It also looks at the matched endpoint, not at the path.
/// </summary>
public sealed class InternalPortMiddleware(RequestDelegate next, IOptions<HostingOptions> options)
{
    private readonly int healthPort = options.Value.HealthPort;

    public Task InvokeAsync(HttpContext context)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<InternalPortMetadata>() is null ||
            context.Connection.LocalPort == healthPort)
        {
            return next(context);
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    }
}
