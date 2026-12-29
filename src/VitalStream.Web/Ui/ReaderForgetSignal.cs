// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Ui;

/// <summary>
/// Tells this browser to delete its reader database (docs/web-reading.md): a one-time cookie that only an answer of this
/// server can set, which <c>js/lock.js</c> reads on the next page and clears. Never in an address, so a link cannot
/// cause it; the <c>__Host-</c> prefix keeps sibling subdomains from planting it. It carries no authority.
/// </summary>
public static class ReaderForgetSignal
{
    public const string CookieName = "__Host-vs_reader_forget";

    /// <summary>As long as browsers keep a cookie: the next page may load much later (offline, browser closed).</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(400);

    public static void Write(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Append(CookieName, "1", new CookieOptions
        {
            HttpOnly = false,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true,
            MaxAge = Lifetime,
        });
    }
}
