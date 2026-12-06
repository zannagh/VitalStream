// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Sealed;

/// <summary>
/// Lets a sealed read through only for a session signed in with a passkey within
/// <see cref="BrowserReaderPolicy.MaxSignInAge"/> (403) that names, in <see cref="GrantHeader"/>, a browser reader grant in
/// force for its account (<see cref="BrowserReaderAccess"/>): 400 without a grant id, 404 for an account whose phone does
/// not hold its keys or an unknown grant, 403 for one not in force, 503 when the anchor does not vouch for the manifest.
/// </summary>
public sealed class BrowserGrantFilter : IEndpointFilter
{
    public const string GrantHeader = "X-VS-Grant";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        http.Response.Headers.CacheControl = "no-store";
        var user = http.RequestServices.GetRequiredService<RequestUser>();
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (!BrowserReaderPolicy.IsRecentSignIn(user.SignedInAt, http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow()))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (http.Request.Headers[GrantHeader] is not [{ } text] || !Guid.TryParseExact(text, "D", out var grantId))
        {
            return Results.BadRequest();
        }

        var access = await http.RequestServices.GetRequiredService<BrowserReaderAccess>().AuthorizeAsync(userId, grantId, http.RequestAborted);
        switch (access.Outcome)
        {
            case BrowserAccessOutcome.Granted:
                http.RequestServices.GetRequiredService<BrowserCaller>().Set(access);
                return await next(context);
            case BrowserAccessOutcome.NotInForce:
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            case BrowserAccessOutcome.Unavailable:
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            default:
                return Results.NotFound();
        }
    }
}
