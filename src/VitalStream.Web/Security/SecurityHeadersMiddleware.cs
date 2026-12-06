// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Components.Endpoints;
using VitalStream.Web.Maps;

namespace VitalStream.Web.Security;

/// <summary>
/// Puts the Content-Security-Policy and related headers on every response, errors included. The one difference between
/// pages: with a tile source set, a page that shows the map may also load images from that one origin.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    // No 'unsafe-*' anywhere. Blazor UI added later must keep that: use a reconnect dialog with its own stylesheet
    // (the default one injects styles) and no inline import map without a nonce.
    public const string ContentSecurityPolicy = BeforeImages + OwnImages + AfterImages;

    private const string BeforeImages = "default-src 'none'; script-src 'self'; style-src 'self'; ";

    private const string OwnImages = "img-src 'self' data:";

    // Workers come from this origin only. Every script sink needs a Trusted Type, and the only policy allowed is the browser
    // reader's, which makes exactly its Worker's URL (docs/web-reading.md); pages build their DOM with textContent.
    private const string AfterImages =
        "; font-src 'self'; connect-src 'self'; manifest-src 'self'; worker-src 'self'; form-action 'self'; base-uri 'none'; " +
        "object-src 'none'; frame-ancestors 'none'; require-trusted-types-for 'script'; trusted-types vs-reader";

    // Passkey features stay available to this origin for sign-in; everything else is off.
    private const string PermissionsPolicy =
        "accelerometer=(), autoplay=(), browsing-topics=(), camera=(), display-capture=(), encrypted-media=(), " +
        "fullscreen=(), geolocation=(), gyroscope=(), hid=(), idle-detection=(), local-fonts=(), magnetometer=(), " +
        "microphone=(), midi=(), payment=(), picture-in-picture=(), publickey-credentials-create=(self), " +
        "publickey-credentials-get=(self), screen-wake-lock=(), serial=(), usb=(), web-share=(), xr-spatial-tracking=()";

    // Covers the hosts below the public host name only, not its siblings.
    private const string StrictTransportSecurity = "max-age=31536000; includeSubDomains";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(Apply, context);
        return next(context);
    }

    /// <summary>The policy of a map page when tiles come from <paramref name="origin"/>.</summary>
    public static string PolicyWithTiles(string origin) => BeforeImages + OwnImages + " " + origin + AfterImages;

    private static string PolicyFor(HttpContext context)
    {
        var page = context.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>()?.Type;
        return context.Response.StatusCode == StatusCodes.Status200OK
            && page?.IsDefined(typeof(ShowsMapAttribute), inherit: false) == true
            && context.RequestServices.GetRequiredService<MapBackground>().Tiles is { } tiles
                ? PolicyWithTiles(tiles.Origin)
                : ContentSecurityPolicy;
    }

    private static Task Apply(object state)
    {
        var context = (HttpContext)state;
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = PolicyFor(context);
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";

        // Not "no-referrer": with it, browsers send "Origin: null" on form posts and the origin check refuses them.
        headers["Referrer-Policy"] = "same-origin";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        headers["Permissions-Policy"] = PermissionsPolicy;
        if (headers.CacheControl.Count == 0)
        {
            headers.CacheControl = "no-store";
        }

        if (context.Request.IsHttps)
        {
            headers.StrictTransportSecurity = StrictTransportSecurity;
        }

        return Task.CompletedTask;
    }
}
