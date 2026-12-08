// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.PhoneMoves;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Authentication.Sessions;
using VitalStream.Web.Sync;

namespace VitalStream.Web.PhoneRecovery;

/// <summary>
/// Recovery of an account whose phone holds its keys (docs/phone-keys.md, recovery). On the account side, after a passkey
/// sign-in at most ten minutes old: <c>POST /account/recovery-device</c> makes the signed-in app a recovery device, and
/// <c>POST /account/phone-keys/freeze</c> freezes changes of the phone for 72 hours. On the device side,
/// <c>GET /sync/v1/recovery</c> gives the recovery seal of the current key epoch.
/// </summary>
public static class PhoneRecoveryEndpoints
{
    public static void MapPhoneRecovery(this RouteGroupBuilder account)
    {
        account.MapPost("/recovery-device", AddDeviceAsync);
        account.MapPost("/phone-keys/freeze", FreezeAsync);
        account.MapDelete("/recovery", CancelOnWebAsync);
        account.MapDelete("/recovery-device", RemoveDevicesAsync);
    }

    public static void MapPhoneRecoveryDevice(this RouteGroupBuilder device)
    {
        device.MapGet("/recovery", SealAsync);
        device.MapPost("/recovery", RequestAsync);
        device.MapDelete("/recovery", CancelAsync);
        device.MapPost("/recovery/code", RotateCodeAsync);
    }

    /// <summary>
    /// The recovery device's change 4 with the code's proof: 200 with <c>dueAt</c> (also for the same request again); 409
    /// with the reason, nothing stored; 404 while the server holds the keys; 503 when the anchor vouches for nothing.
    /// </summary>
    private static async Task<IResult> RequestAsync(
        RecoveryRequest? body, DeviceCaller caller, PhoneRecoveries recoveries, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var result = await recoveries.RequestAsync(caller.UserId, caller.DeviceId, body, cancellationToken);
        return result.Outcome switch
        {
            RecoveryOutcome.Waiting => Results.Ok(new { dueAt = result.DueAt }),
            RecoveryOutcome.Refused => Results.Json(new { reason = result.Reason }, statusCode: StatusCodes.Status409Conflict),
            RecoveryOutcome.NotPhoneAccount => Results.NotFound(),
            RecoveryOutcome.Unavailable => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            _ => Results.BadRequest(),
        };
    }

    /// <summary>
    /// Cancels the waiting recovery: from the pinned phone (then no recovery may start for seven days) or from the recovery
    /// device that asked. 204; 404 when none waits; 403 from any other device.
    /// </summary>
    private static async Task<IResult> CancelAsync(DeviceCaller caller, PhoneRecoveryControls controls, CancellationToken cancellationToken) =>
        Answer(await controls.CancelAsync(caller.UserId, caller.DeviceId, cancellationToken));

    /// <summary>The pinned phone's new recovery seal and verifier for the current key epoch, a freeze included: 204, else 403.</summary>
    private static async Task<IResult> RotateCodeAsync(
        MoveRecovery? body, DeviceCaller caller, PhoneRecoveryControls controls, CancellationToken cancellationToken) =>
        await controls.RotateCodeAsync(caller.UserId, caller.DeviceId, body, cancellationToken)
            ? Results.NoContent()
            : Results.StatusCode(StatusCodes.Status403Forbidden);

    /// <summary>
    /// The owner cancels the waiting recovery on the web, after a passkey sign-in at most ten minutes old: once, until the
    /// pinned phone acts or a recovery is carried out (403 after that).
    /// </summary>
    private static async Task<IResult> CancelOnWebAsync(RequestUser user, PhoneRecoveryControls controls, TimeProvider time, CancellationToken cancellationToken) =>
        user.UserId is not { } userId ? Results.Unauthorized()
        : !RecoveryDevicePolicy.IsFresh(user.SignedInAt, time.GetUtcNow()) ? Results.StatusCode(StatusCodes.Status403Forbidden)
        : Answer(await controls.CancelAsync(userId, null, cancellationToken));

    /// <summary>The owner unpairs the recovery device (and cancels what it asked), after a fresh passkey sign-in: 204, or 404.</summary>
    private static async Task<IResult> RemoveDevicesAsync(RequestUser user, PhoneRecoveryControls controls, TimeProvider time, CancellationToken cancellationToken) =>
        user.UserId is not { } userId ? Results.Unauthorized()
        : !RecoveryDevicePolicy.IsFresh(user.SignedInAt, time.GetUtcNow()) ? Results.StatusCode(StatusCodes.Status403Forbidden)
        : await controls.RemoveRecoveryDevicesAsync(userId, cancellationToken) switch
        {
            null => Results.StatusCode(StatusCodes.Status403Forbidden),
            > 0 => Results.NoContent(),
            _ => Results.NotFound(),
        };

    private static IResult Answer(RecoveryCancelOutcome outcome) => outcome switch
    {
        RecoveryCancelOutcome.Cancelled => Results.NoContent(),
        RecoveryCancelOutcome.NotFound => Results.NotFound(),
        _ => Results.StatusCode(StatusCodes.Status403Forbidden),
    };

    private static async Task<IResult> AddDeviceAsync(
        RecoveryDeviceRequest? body, RequestUser user, RecoveryDevices devices, TimeProvider time, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (!RecoveryDevicePolicy.IsFresh(user.SignedInAt, time.GetUtcNow()))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var result = await devices.AddAsync(userId, body, cancellationToken);
        return result.Outcome switch
        {
            RecoveryDeviceOutcome.Added => Results.Ok(new { deviceId = result.DeviceId, expiresAt = result.ExpiresAt }),
            RecoveryDeviceOutcome.NotPhoneAccount => Results.NotFound(),
            RecoveryDeviceOutcome.AlreadyOne => Results.Conflict(),
            _ => Results.BadRequest(),
        };
    }

    private static async Task<IResult> FreezeAsync(RequestUser user, PhoneKeysFreeze freeze, TimeProvider time, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (!RecoveryDevicePolicy.IsFresh(user.SignedInAt, time.GetUtcNow()))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await freeze.FreezeAsync(userId, cancellationToken) is { } until ? Results.Ok(new { frozenUntil = until }) : Results.NotFound();
    }

    private static async Task<IResult> SealAsync(DeviceCaller caller, RecoverySeals seals, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var read = await seals.ReadAsync(caller.UserId, caller.DeviceId, cancellationToken);
        return read switch
        {
            { Forbidden: true } => Results.StatusCode(StatusCodes.Status403Forbidden),
            { View: { } view } => Results.Ok(view),
            _ => Results.NotFound(),
        };
    }
}
