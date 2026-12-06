// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Devices;

/// <summary>
/// The web's side of browser readers (docs/web-reading.md), for accounts whose phone holds the keys only; every other
/// account gets 404, so nothing here changes an account that did not opt in. Making a request needs a passkey sign-in
/// within <see cref="BrowserReaderPolicy.MaxSignInAge"/>. Stopping a reader only takes rights away, so it needs no step-up.
/// </summary>
public static class BrowserReaderEndpoints
{
    public static void MapBrowserReaders(this RouteGroupBuilder account)
    {
        account.MapPost("/browser-readers/requests", RequestAsync);
        account.MapGet("/browser-readers/requests/{id:guid}", RequestStatusAsync);
        account.MapGet("/browser-readers", ListAsync);
        account.MapDelete("/browser-readers/{id:guid}", StopAsync);
    }

    private static async Task<IResult> RequestAsync(
        BrowserReaderRequestBody? body, RequestUser user, BrowserReaderRequests requests, TimeProvider time, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (!BrowserReaderPolicy.IsRecentSignIn(user.SignedInAt, time.GetUtcNow()))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var result = await requests.CreateAsync(userId, body?.PublicKey, body?.SecretHash, body?.AuthSecret, cancellationToken);
        return result.Outcome switch
        {
            BrowserRequestOutcome.Created => Results.Ok(new BrowserRequestView(result.RequestId, "pending", null, result.ExpiresAt.ToUnixTimeMilliseconds())),
            BrowserRequestOutcome.BadRequest => Results.BadRequest(),
            BrowserRequestOutcome.TooMany => Results.StatusCode(StatusCodes.Status429TooManyRequests),
            _ => Results.NotFound(),
        };
    }

    private static async Task<IResult> RequestStatusAsync(Guid id, RequestUser user, BrowserReaderRequests requests, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        var status = await requests.StatusAsync(userId, id, cancellationToken);
        return status switch
        {
            { State: BrowserRequestState.Unknown } => Results.NotFound(),
            _ => Results.Ok(new BrowserRequestView(id, status.State.ToString().ToLowerInvariant(), status.GrantId, status.ExpiresAt!.Value.ToUnixTimeMilliseconds())),
        };
    }

    private static async Task<IResult> ListAsync(RequestUser user, BrowserReaderGrants grants, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        return await grants.ListAsync(userId, cancellationToken) is { } list ? Results.Ok(list) : Results.NotFound();
    }

    private static async Task<IResult> StopAsync(Guid id, RequestUser user, BrowserReaderGrants grants, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        return await grants.StopAsync(userId, id, cancellationToken) == BrowserStopOutcome.Stopped ? Results.NoContent() : Results.NotFound();
    }
}
