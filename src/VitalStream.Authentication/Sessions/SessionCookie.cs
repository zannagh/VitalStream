// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http;

namespace VitalStream.Authentication.Sessions;

/// <summary>Writes and removes the session cookie.</summary>
public static class SessionCookie
{
    /// <summary>
    /// Set with every new session and readable by script: <c>js/lock.js</c> makes the other tabs drop what they opened, which
    /// may be another account's, and clears it. It says only that a sign-in happened and carries no authority.
    /// </summary>
    public const string SignedInName = "__Host-vs_signed_in";

    public static void Write(HttpResponse response, IssuedSession issued)
    {
        response.Cookies.Append(SessionPolicy.CookieName, issued.Token, Options(issued.Session.ExpiresAt));
        var signal = Options(issued.Session.ExpiresAt);
        signal.HttpOnly = false;
        response.Cookies.Append(SignedInName, "1", signal);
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
