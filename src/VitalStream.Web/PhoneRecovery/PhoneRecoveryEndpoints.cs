// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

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
    }

    public static void MapPhoneRecoveryDevice(this RouteGroupBuilder device) => device.MapGet("/recovery", SealAsync);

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
        return await seals.ReadAsync(caller.UserId, cancellationToken) is { } seal ? Results.Ok(seal) : Results.NotFound();
    }
}
