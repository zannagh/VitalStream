// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Devices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Authentication.PhoneRecovery;

namespace VitalStream.Web.Sync;

/// <summary>
/// Moving the keys to a new phone (docs/phone-keys.md, a new phone). <c>POST /sync/v1/handoff</c> from the pinned phone, signed
/// with its upload key, keeps its keys, sealed to the new phone's QR key, for the account's recovery device (204; 403
/// otherwise). <c>GET /sync/v1/handoff</c> gives them to that device (404 when none waits). <c>POST /sync/v1/handoff/change</c>
/// from it takes the co-signed change 3 that makes it the phone, with the owner's proof of the recovery code and the seals:
/// 200 with the counter and hash, 409 with the reason.
/// </summary>
public static class PhoneHandoffEndpoints
{
    public static void MapPhoneHandoff(this RouteGroupBuilder device)
    {
        device.MapPost("/handoff", HandOffAsync);
        device.MapGet("/handoff", Fetch);
        device.MapPost("/handoff/change", TakeOverAsync);
    }

    private static async Task<IResult> HandOffAsync(
        PhoneHandoffUpload? body, DeviceCaller caller, PhoneSuccessors successors, CancellationToken cancellationToken) =>
        await successors.HandOffAsync(caller.UserId, caller.DeviceId, body, cancellationToken)
            ? Results.NoContent()
            : Results.StatusCode(StatusCodes.Status403Forbidden);

    private static IResult Fetch(DeviceCaller caller, PhoneHandoffs handoffs, DeviceGrants grants, HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        return grants.IsRecovery(caller.DeviceId, caller.UserId) && handoffs.Find(caller.UserId, caller.DeviceId) is { } handoff
            ? Results.Ok(new { handoffId = handoff.HandoffId, enc = handoff.Enc, ciphertext = handoff.Ciphertext })
            : Results.NotFound();
    }

    private static async Task<IResult> TakeOverAsync(
        HandoffChangeRequest? body, DeviceCaller caller, PhoneSuccessors successors, DeviceGrants grants, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var result = await successors.TakenOverAsync(caller.UserId, caller.DeviceId, body, cancellationToken);
        if (result is null && !grants.IsRecovery(caller.DeviceId, caller.UserId))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        result ??= await successors.TakeOverAsync(caller.UserId, caller.DeviceId, body, cancellationToken);
        return result.Outcome switch
        {
            PhoneIntakeOutcome.Accepted => Results.Ok(new PhoneManifestReceipt(result.Counter, result.Hash!)),
            PhoneIntakeOutcome.Refused => Results.Json(new PhoneManifestRefused(result.Reason!), statusCode: StatusCodes.Status409Conflict),
            PhoneIntakeOutcome.BadRequest => Results.BadRequest(),
            PhoneIntakeOutcome.TooMany => Results.StatusCode(StatusCodes.Status429TooManyRequests),
            PhoneIntakeOutcome.NotPhoneAccount => Results.NotFound(),
            _ => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
        };
    }
}
