// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Limits;

/// <summary>
/// Wraps the session lookup: a client whose window of missed lookups is used up gets 429 before its cookie reaches the
/// database. Only a cookie that named no live session is charged, after the request; valid sessions never are.
/// </summary>
public sealed class SessionLookupLimitMiddleware(RequestDelegate next, IdentityLimiters limiters)
{
    public async Task InvokeAsync(HttpContext context, RequestUser user)
    {
        if (!context.Request.Cookies.ContainsKey(SessionPolicy.CookieName))
        {
            await next(context);
            return;
        }

        var keys = ClientKey.For(context.Connection.RemoteIpAddress);
        if (!limiters.SessionLookups.HasPermit(keys))
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return;
        }

        await next(context);
        if (user.UserId is null)
        {
            limiters.SessionLookups.TryAcquire(keys);
        }
    }
}
