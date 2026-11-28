// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Limits;

/// <summary>Runs before the session lookup: a client sending more session cookies than its window allows gets 429.</summary>
public sealed class SessionLookupLimitMiddleware(RequestDelegate next, IdentityLimiters limiters)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Cookies.ContainsKey(SessionPolicy.CookieName) &&
            !limiters.SessionLookups.TryAcquire(ClientKey.For(context.Connection.RemoteIpAddress)))
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return Task.CompletedTask;
        }

        return next(context);
    }
}
