// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using VitalStream.Authentication.Apple;
using VitalStream.Web.Api;
using VitalStream.Web.Hosting;
using VitalStream.Web.Sync;

namespace VitalStream.Web.Security;

/// <summary>
/// Refuses requests that a page on another origin could have caused. This covers sibling subdomains, which
/// SameSite cookies do not.
/// <list type="bullet">
/// <item>Every state change and every WebSocket handshake must carry the configured origin.</item>
/// <item>On the Blazor hub, any request that names an origin must name that one.</item>
/// </list>
/// Without a configured origin, all of these are refused. The exemptions are the phone's sync API
/// (<see cref="SyncPaths"/>) and the REST API (<see cref="ApiPaths"/>): they authenticate with a bearer credential only
/// and never read the session cookie, so a request from another origin carries no authority there. Apple's two posts are
/// exempt too: its notifications (server to server, verified by Apple's signature) and the sign-in callback, which
/// Apple's page posts cross-site (Origin <c>https://appleid.apple.com</c>, <c>null</c> or none); the callback acts only
/// on state sealed in this browser's correlation cookie, and the session cookie (Lax) does not travel with it.
/// </summary>
public sealed class OriginCheckMiddleware(RequestDelegate next, IOptions<HostingOptions> options)
{
    private const string HubPath = "/_blazor";

    private const string AppleOrigin = "https://appleid.apple.com";

    private readonly string? publicOrigin =
        WebOrigin.TryNormalize(options.Value.PublicOrigin, out var origin) ? origin : null;

    public Task InvokeAsync(HttpContext context)
    {
        if (IsAllowed(context.Request))
        {
            return next(context);
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }

    private static bool IsSafeMethod(string method)
    {
        return HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);
    }

    // HTTP/2 WebSockets use CONNECT, which is not a safe method, so they need no special case.
    private static bool IsWebSocketUpgrade(HttpRequest request)
    {
        return request.Headers.Upgrade.Any(
            value => value?.Contains("websocket", StringComparison.OrdinalIgnoreCase) == true);
    }

    private static bool IsFromApple(HttpRequest request, StringValues origin)
    {
        if (!HttpMethods.IsPost(request.Method) || IsWebSocketUpgrade(request))
        {
            return false;
        }

        if (request.Path.Equals(AppleUrls.NotificationsPath, StringComparison.Ordinal))
        {
            return true;
        }

        return request.Path.Equals(AppleUrls.CallbackPath, StringComparison.Ordinal) &&
               (origin.Count == 0 || (origin.Count == 1 && origin[0] is "null" or AppleOrigin));
    }

    private bool IsAllowed(HttpRequest request)
    {
        if ((SyncPaths.IsSync(request.Path) || ApiPaths.IsApi(request.Path)) && !IsWebSocketUpgrade(request))
        {
            return true;
        }

        var origin = request.Headers.Origin;
        if (IsFromApple(request, origin))
        {
            return true;
        }

        var required = !IsSafeMethod(request.Method) || IsWebSocketUpgrade(request) ||
                       (origin.Count > 0 && request.Path.StartsWithSegments(HubPath));

        return !required ||
               (publicOrigin is not null && origin.Count == 1 &&
                string.Equals(origin[0], publicOrigin, StringComparison.Ordinal));
    }
}
