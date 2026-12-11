// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Crypto.Hpke;
using VitalStream.Web.Sync;

namespace VitalStream.Web.PhoneMoves;

/// <summary>
/// <c>/sync/v1/phone-move</c>: the phone's side of the move. <c>handoff</c> takes the code from the QR and the phone's
/// one-time X25519 key and gives the server's keys sealed to it; <c>complete</c> takes the change 2 manifest with its
/// seals and switches the account to phone keys. No new move starts any more, so only <c>head</c> answers anything but
/// 404; the rest goes next. See docs/phone-keys.md.
/// </summary>
public static class PhoneMoveDeviceEndpoints
{
    public static void MapPhoneMoveDevice(this RouteGroupBuilder device)
    {
        device.MapPost("/phone-move/handoff", HandOffAsync);
        device.MapPost("/phone-move/complete", CompleteAsync);
        device.MapGet("/phone-move/samples", SamplesAsync);
        device.MapGet("/phone-move/head", HeadAsync);
    }

    /// <summary>
    /// The account's newest phone manifest, for the phone the keys moved to: after a lost reply to its change 2 it confirms
    /// that change if this is it. 404 for any other phone, or while the account holds server keys.
    /// </summary>
    private static async Task<IResult> HeadAsync(
        DeviceCaller caller,
        PhoneMoveHead heads,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var head = await heads.FindAsync(caller.UserId, caller.DeviceId, cancellationToken);
        return head is null ? Results.NotFound() : Results.Ok(new PhoneManifestReceipt(head.Counter, head.Hash));
    }

    /// <summary>
    /// The test read: every listed group and epoch that holds data, and one stored record of each, sealed, for the phone
    /// the keys were handed to. 404 when no such move waits.
    /// </summary>
    private static async Task<IResult> SamplesAsync(
        Guid moveId,
        DeviceCaller caller,
        PhoneMoveTestRead testRead,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var answer = await testRead.ReadAsync(caller.UserId, caller.DeviceId, moveId, cancellationToken);
        return answer is null ? Results.NotFound() : Results.Ok(answer);
    }

    private static async Task<IResult> HandOffAsync(
        PhoneMoveHandoffRequest body,
        DeviceCaller caller,
        PhoneMoveHandoff handoff,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var result = await handoff.HandOffAsync(
            caller.UserId,
            caller.DeviceId,
            body.MoveId,
            body.Code,
            body.PublicKey,
            cancellationToken);
        return result switch
        {
            { Outcome: PhoneMoveOutcome.Done, Value: HpkeSealed sealedKeys } =>
                Results.Ok(new PhoneMoveHandoffView(sealedKeys.EncapsulatedKey, sealedKeys.Ciphertext)),
            _ => Answer(result),
        };
    }

    private static async Task<IResult> CompleteAsync(
        PhoneMoveCompletion body,
        DeviceCaller caller,
        PhoneMoveSwitch moveSwitch,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var result = await moveSwitch.CompleteAsync(caller.UserId, caller.DeviceId, body, cancellationToken);
        return result switch
        {
            { Outcome: PhoneMoveOutcome.Done, Value: PhoneAnchor head } =>
                Results.Ok(new PhoneManifestReceipt(head.Counter, head.Hash)),
            _ => Answer(result),
        };
    }

    private static IResult Answer(PhoneMoveResult result) => result.Outcome switch
    {
        PhoneMoveOutcome.BadRequest => Results.BadRequest(),
        PhoneMoveOutcome.NotFound => Results.NotFound(),
        PhoneMoveOutcome.BadCode => Results.StatusCode(StatusCodes.Status403Forbidden),
        PhoneMoveOutcome.Unavailable => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
        PhoneMoveOutcome.Refused => Results.Json(new PhoneMoveRefused(result.Reason!), statusCode: StatusCodes.Status409Conflict),
        _ => Results.Json(new PhoneMoveRefused(result.Outcome.ToString()), statusCode: StatusCodes.Status409Conflict),
    };
}
