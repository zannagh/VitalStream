// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;

namespace VitalStream.Web.Sync;

/// <summary>
/// <c>/sync/v1/browser-grants</c>: the phone's side of browser readers (docs/web-reading.md), for accounts whose phone holds
/// the keys only; every other account gets 404. The phone posts the grant it signed for a browser's request, after the
/// change 0 manifest that lists it, and reads the list to see which browsers were stopped from the web.
/// </summary>
public static class BrowserGrantEndpoints
{
    public static void MapBrowserGrants(this RouteGroupBuilder device)
    {
        device.MapGet("/browser-grants", ListAsync);
        device.MapPost("/browser-grants", PostAsync);
        device.MapGet("/browser-grants/requests/{id:guid}", RequestAsync);
    }

    /// <summary>
    /// A browser's request, which the phone fetches by the QR's id and checks before showing it as approvable: pending,
    /// the QR's public key, the SHA-256 of the QR's secret. 404 for an unknown request or another account's kind.
    /// </summary>
    private static async Task<IResult> RequestAsync(
        Guid id,
        DeviceCaller caller,
        BrowserReaderRequests requests,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        return await requests.ForPhoneAsync(caller.UserId, id, cancellationToken) is { } request ? Results.Ok(request) : Results.NotFound();
    }

    private static async Task<IResult> ListAsync(DeviceCaller caller, BrowserReaderGrants grants, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        await grants.SweepAsync(caller.UserId, cancellationToken);
        return await grants.ListAsync(caller.UserId, cancellationToken) is { } list ? Results.Ok(list) : Results.NotFound();
    }

    /// <summary>
    /// 200 once stored, also for the same grant again; 409 with the rule that refused it (nothing is stored); 400 for a
    /// missing field or a wrong size; 503 when the anchor does not vouch for the stored manifest; 403 from a phone that must
    /// first be confirmed after a reset, as for uploads.
    /// </summary>
    private static async Task<IResult> PostAsync(
        BrowserGrantUpload? body, DeviceCaller caller, BrowserGrantIntake intake, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (caller.NeedsReconfirm)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var result = await intake.AcceptAsync(caller.UserId, body, cancellationToken);
        return result.Outcome switch
        {
            BrowserGrantOutcome.Accepted => Results.Ok(),
            BrowserGrantOutcome.BadRequest => Results.BadRequest(),
            BrowserGrantOutcome.Refused => Results.Json(new BrowserGrantRefused(result.Reason!), statusCode: StatusCodes.Status409Conflict),
            BrowserGrantOutcome.NotPhoneAccount => Results.NotFound(),
            _ => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
        };
    }
}
