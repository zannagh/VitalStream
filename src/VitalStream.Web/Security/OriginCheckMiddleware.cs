// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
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
/// and never read the session cookie, so a request from another origin carries no authority there.
/// </summary>
public sealed class OriginCheckMiddleware(RequestDelegate next, IOptions<HostingOptions> options)
{
    private const string HubPath = "/_blazor";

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

    private bool IsAllowed(HttpRequest request)
    {
        if ((SyncPaths.IsSync(request.Path) || ApiPaths.IsApi(request.Path)) && !IsWebSocketUpgrade(request))
        {
            return true;
        }

        var origin = request.Headers.Origin;
        var required = !IsSafeMethod(request.Method) || IsWebSocketUpgrade(request) ||
                       (origin.Count > 0 && request.Path.StartsWithSegments(HubPath));

        return !required ||
               (publicOrigin is not null && origin.Count == 1 &&
                string.Equals(origin[0], publicOrigin, StringComparison.Ordinal));
    }
}
