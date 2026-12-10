// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Web.PhoneSetup;

/// <summary>
/// Holds a signed-in account whose setup has not finished (<see cref="AccountState"/> other than ready) to the setup: its
/// pages redirect to <c>/setup</c>, and its account endpoints answer <c>409 {"reason":"setup"}</c>, both except the few
/// the setup needs (the setup itself, passkeys, notices, deleting the account). Closed by default: a page or account
/// endpoint not listed here is refused, so devices, API keys, webhooks, management keys, browser readers, export, reset
/// and invites wait for a ready account. The passphrase setup is refused here too: such an account never gets one.
/// </summary>
public sealed class PendingSetupMiddleware(RequestDelegate next)
{
    public const string Reason = "setup";

    public const string SetupPage = "/setup";

    private static readonly string[] OpenPages = [SetupPage, "/security/passkeys", "/security/delete"];

    private static readonly string[] OpenEndpointPrefixes = ["/account/passkeys", "/account/notices", "/account/deletion"];

    private static readonly string[] OpenEndpoints = ["/account/setup/qr", "/account/setup/consent"];

    public async Task InvokeAsync(HttpContext http, RequestUser user, BoundContextFactory contexts)
    {
        var page = http.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>() is not null;
        var path = http.Request.Path.Value?.TrimEnd('/') is { Length: > 0 } trimmed ? trimmed : "/";
        if (user.UserId is not { } userId || !(page || IsAccountEndpoint(http.Request, path)) || IsOpen(http.Request, path, page))
        {
            await next(http);
            return;
        }

        await using (var context = contexts.For(userId))
        {
            if (await context.Users.AnyAsync(u => u.AccountState == AccountState.Ready, http.RequestAborted))
            {
                await next(http);
                return;
            }
        }

        if (page)
        {
            http.Response.Redirect(SetupPage);
            return;
        }

        http.Response.Headers.CacheControl = "no-store";
        await Results.Json(new { reason = Reason }, statusCode: StatusCodes.Status409Conflict).ExecuteAsync(http);
    }

    private static bool IsAccountEndpoint(HttpRequest request, string path) =>
        path.StartsWith("/account/", StringComparison.OrdinalIgnoreCase)
        || (HttpMethods.IsPost(request.Method) && string.Equals(path, "/auth/invites", StringComparison.OrdinalIgnoreCase));

    private static bool IsOpen(HttpRequest request, string path, bool page)
    {
        if (page)
        {
            return OpenPages.Contains(path, StringComparer.OrdinalIgnoreCase);
        }

        return OpenEndpoints.Contains(path, StringComparer.OrdinalIgnoreCase)
            || (HttpMethods.IsGet(request.Method) && string.Equals(path, "/account/setup", StringComparison.OrdinalIgnoreCase))
            || OpenEndpointPrefixes.Any(p => path.Equals(p, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase));
    }
}
