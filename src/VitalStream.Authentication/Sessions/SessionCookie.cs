// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http;

namespace VitalStream.Authentication.Sessions;

/// <summary>Writes and removes the session cookie.</summary>
public static class SessionCookie
{
    public static void Write(HttpResponse response, IssuedSession issued)
    {
        response.Cookies.Append(SessionPolicy.CookieName, issued.Token, Options(issued.Session.ExpiresAt));
    }

    public static void Clear(HttpResponse response)
    {
        response.Cookies.Delete(SessionPolicy.CookieName, Options(expires: null));
    }

    private static CookieOptions Options(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        IsEssential = true,
        Expires = expires,
    };
}
