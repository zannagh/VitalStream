// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http;

namespace VitalStream.Authentication.Sessions;

/// <summary>
/// Binds the request to the account of a valid session cookie. A cookie that names no live session is removed. The
/// database is only read when a cookie is present.
/// </summary>
public sealed class SessionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, SessionStore sessions, RequestUser user)
    {
        if (context.Request.Cookies.TryGetValue(SessionPolicy.CookieName, out var token) && token.Length > 0)
        {
            var session = await sessions.ResumeAsync(token, context.RequestAborted);
            if (session is null)
            {
                SessionCookie.Clear(context.Response);
            }
            else
            {
                user.SignIn(session.UserId, session.Id, session.CreatedAt);
            }
        }

        await next(context);
    }
}
