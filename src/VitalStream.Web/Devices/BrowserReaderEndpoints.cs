// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Devices;

/// <summary>
/// The web's side of browser readers (docs/web-reading.md), for accounts whose phone holds the keys only; every other
/// account gets 404, so nothing here changes an account that did not opt in. Every route needs a session at most
/// <see cref="BrowserReaderPolicy.MaxSignInAge"/> old (403), so a stolen stale cookie sees no reader and no request.
/// </summary>
public static class BrowserReaderEndpoints
{
    public static void MapBrowserReaders(this RouteGroupBuilder account)
    {
        account.MapPost("/browser-readers/requests", RequestAsync);
        account.MapGet("/browser-readers/requests/{id:guid}", RequestStatusAsync);
        account.MapGet("/browser-readers", ListAsync);
        account.MapDelete("/browser-readers/{id:guid}", StopAsync);
        account.MapPut("/browser-readers/{id:guid}/cache", CacheAsync);
    }

    private static async Task<IResult> RequestAsync(
        BrowserReaderRequestBody? body, RequestUser user, BrowserReaderRequests requests, TimeProvider time, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (Refusal(user, time) is { } refused)
        {
            return refused;
        }

        var userId = user.UserId!.Value;
        var result = await requests.CreateAsync(
            userId,
            body?.PublicKey,
            body?.SecretHash,
            body?.AuthSecret,
            http.Request.Headers.UserAgent.ToString(),
            cancellationToken);
        return result.Outcome switch
        {
            BrowserRequestOutcome.Created => Results.Ok(new BrowserRequestView(result.RequestId, userId, "pending", null, result.ExpiresAt.ToUnixTimeMilliseconds())),
            BrowserRequestOutcome.BadRequest => Results.BadRequest(),
            BrowserRequestOutcome.TooMany => Results.StatusCode(StatusCodes.Status429TooManyRequests),
            _ => Results.NotFound(),
        };
    }

    private static async Task<IResult> RequestStatusAsync(
        Guid id, RequestUser user, BrowserReaderRequests requests, TimeProvider time, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (Refusal(user, time) is { } refused)
        {
            return refused;
        }

        var userId = user.UserId!.Value;
        var status = await requests.StatusAsync(userId, id, cancellationToken);
        return status switch
        {
            { State: BrowserRequestState.Unknown } => Results.NotFound(),
            _ => Results.Ok(new BrowserRequestView(id, userId, status.State.ToString().ToLowerInvariant(), status.GrantId, status.ExpiresAt!.Value.ToUnixTimeMilliseconds())),
        };
    }

    private static async Task<IResult> ListAsync(RequestUser user, BrowserReaderGrants grants, TimeProvider time, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (Refusal(user, time) is { } refused)
        {
            return refused;
        }

        return await grants.ListAsync(user.UserId!.Value, cancellationToken) is { } list ? Results.Ok(list) : Results.NotFound();
    }

    private static async Task<IResult> StopAsync(Guid id, RequestUser user, BrowserReaderGrants grants, TimeProvider time, CancellationToken cancellationToken)
    {
        if (Refusal(user, time) is { } refused)
        {
            return refused;
        }

        return await grants.StopAsync(user.UserId!.Value, id, cancellationToken) == BrowserStopOutcome.Stopped ? Results.NoContent() : Results.NotFound();
    }

    // The owner's setting: may this reader keep a sealed cache in its browser? 204, or 404 for no such running reader.
    private static async Task<IResult> CacheAsync(
        Guid id, BrowserCacheBody? body, RequestUser user, BrowserReaderGrants grants, TimeProvider time, CancellationToken cancellationToken)
    {
        if (Refusal(user, time) is { } refused)
        {
            return refused;
        }

        if (body?.On is not { } on)
        {
            return Results.BadRequest();
        }

        return await grants.SetCacheAsync(user.UserId!.Value, id, on, cancellationToken) == BrowserCacheOutcome.Set ? Results.NoContent() : Results.NotFound();
    }

    // 401 without a session, 403 for one older than the 12 hours; null when the request may go on.
    private static IResult? Refusal(RequestUser user, TimeProvider time) =>
        user.UserId is null ? Results.Unauthorized()
        : !BrowserReaderPolicy.IsRecentSignIn(user.SignedInAt, time.GetUtcNow()) ? Results.StatusCode(StatusCodes.Status403Forbidden)
        : null;
}
