// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// The correlation cookie that binds a round trip to Apple to the browser that started it. <c>__Host-</c>, HttpOnly,
/// Secure. It must be SameSite=None: Apple's callback is a cross-site form POST, which a Lax or Strict cookie does not
/// travel with. That is safe for this cookie only: it carries no authority, just the sealed state that the callback's
/// <c>state</c> must match, and it is cleared at the callback. The session cookie stays Lax.
/// </summary>
public static class AppleFlowCookie
{
    public const string Name = "__Host-vs_apple";

    public static void Write(HttpResponse response, string sealedFlow)
    {
        response.Cookies.Append(Name, sealedFlow, Options(AppleFlowSealer.Lifetime));
    }

    public static string? Read(HttpRequest request) => request.Cookies.TryGetValue(Name, out var value) ? value : null;

    public static void Clear(HttpResponse response) => response.Cookies.Delete(Name, Options(maxAge: null));

    private static CookieOptions Options(TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.None,
        Path = "/",
        IsEssential = true,
        MaxAge = maxAge,
    };
}
