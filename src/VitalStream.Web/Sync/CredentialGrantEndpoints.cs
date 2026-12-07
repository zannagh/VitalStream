// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.CredentialGrants;

namespace VitalStream.Web.Sync;

/// <summary>
/// <c>/sync/v1/credential-grants</c>: the phone re-approves API readers and webhooks after the move to phone keys
/// (docs/phone-keys.md), for accounts whose phone holds the keys only; every other account gets 404. The phone lists
/// them, then posts the grant it signed for one, after the change 0 manifest that lists it.
/// </summary>
public static class CredentialGrantEndpoints
{
    public static void MapCredentialGrants(this RouteGroupBuilder device)
    {
        device.MapGet("/credential-grants", ListAsync);
        device.MapPost("/credential-grants", PostAsync);
    }

    private static async Task<IResult> ListAsync(DeviceCaller caller, CredentialGrantList list, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        return await list.ListAsync(caller.UserId, cancellationToken) is { } found ? Results.Ok(found) : Results.NotFound();
    }

    /// <summary>
    /// 200 once stored, also for the same grant again; 409 with the rule that refused it (nothing is stored); 400 for a
    /// missing field or a wrong size; 503 when the anchor does not vouch for the stored manifest; 403 from a phone that must
    /// first be confirmed after a reset.
    /// </summary>
    private static async Task<IResult> PostAsync(
        CredentialGrantUpload? body, DeviceCaller caller, CredentialGrantIntake intake, HttpContext http, CancellationToken cancellationToken)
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
