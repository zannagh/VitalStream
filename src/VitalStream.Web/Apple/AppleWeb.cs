// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using VitalStream.Authentication;
using VitalStream.Authentication.Apple;
using VitalStream.Authentication.Sessions;
using VitalStream.Web.Hosting;

namespace VitalStream.Web.Apple;

/// <summary>Helpers shared by the Apple endpoints.</summary>
public static class AppleWeb
{
    /// <summary>The return URL registered with Apple: the public origin and <see cref="AppleUrls.CallbackPath"/>.</summary>
    public static string? RedirectUri(HostingOptions hosting) =>
        WebOrigin.TryNormalize(hosting.PublicOrigin, out var origin) ? origin + AppleUrls.CallbackPath : null;

    /// <summary>
    /// The authorization URL: code flow with <c>form_post</c>, the email scope (informational only), the flow's state and
    /// the hash of its nonce. Apple documents no PKCE; the nonce and the cookie-bound state stand in for it.
    /// </summary>
    public static string AuthorizeUrl(string servicesId, string redirectUri, AppleFlow flow) =>
        QueryHelpers.AddQueryString(AppleUrls.Authorize, new Dictionary<string, string?>
        {
            ["client_id"] = servicesId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["response_mode"] = "form_post",
            ["scope"] = "email",
            ["state"] = flow.State,
            ["nonce"] = AppleFlowSealer.NonceFor(flow.Nonce),
        });

    /// <summary>The hash of the session cookie the request came with, if it looks like one.</summary>
    public static byte[]? SessionHash(HttpRequest request) =>
        request.Cookies.TryGetValue(SessionPolicy.CookieName, out var token) && SecretTokens.IsPlausible(token)
            ? request.HttpContext.RequestServices.GetRequiredService<TokenHashes>().Session(token)
            : null;

    /// <summary>
    /// Caps what Apple's posts may send at <paramref name="maxBytes"/>: a declared larger body is refused unread, and a
    /// body without a declared length fails once it grows past the cap.
    /// </summary>
    public static bool LimitBody(HttpContext http, long maxBytes)
    {
        if (http.Request.ContentLength > maxBytes)
        {
            return false;
        }

        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = maxBytes;
        }

        return true;
    }

    /// <summary>A 303 to the page with the outcome, so the browser follows with a GET (which carries the Lax session cookie).</summary>
    public static IResult SeeOther(HttpContext http, AppleOutcome outcome)
    {
        http.Response.Headers.Location = "/?apple=" + outcome.ToString().ToLowerInvariant();
        return Results.StatusCode(StatusCodes.Status303SeeOther);
    }
}
