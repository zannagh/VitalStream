// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Api;

/// <summary>
/// The second lock on <c>/api</c>: an endpoint runs only when <see cref="ApiAuthMiddleware"/> set a caller, and answers
/// 401 otherwise. It guards against an endpoint becoming reachable without the middleware (a routing or pipeline
/// change), so no handler has to remember to check.
/// </summary>
public sealed class ApiCallerFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var caller = context.HttpContext.RequestServices.GetService<ApiCaller>();
        if (caller is null || !caller.IsSet)
        {
            context.HttpContext.Response.Headers.WWWAuthenticate = "Bearer";
            return Results.Unauthorized();
        }

        return await next(context);
    }
}
