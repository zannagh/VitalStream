// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http;

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// The cookie that binds a ceremony to the browser that started it. <c>__Host-</c>, HttpOnly and Strict: only this
/// origin's own requests carry it, and only for the ceremony's lifetime. A new ceremony replaces it.
/// </summary>
public static class CeremonyCookie
{
    public const string Name = "__Host-vs_ceremony";

    public static void Write(HttpResponse response, SealedCeremony ceremony)
    {
        response.Cookies.Append(Name, ceremony.Binding, Options(CeremonySealer.Lifetime));
    }

    public static string? Read(HttpRequest request) => request.Cookies.TryGetValue(Name, out var value) ? value : null;

    public static void Clear(HttpResponse response) => response.Cookies.Delete(Name, Options(maxAge: null));

    private static CookieOptions Options(TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        IsEssential = true,
        MaxAge = maxAge,
    };
}
