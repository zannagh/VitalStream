// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Authentication.Sessions;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Hosting;
using VitalStream.Web.PhoneSetup;
using VitalStream.Web.Sync;

namespace VitalStream.Web.PhoneRecovery;

/// <summary>
/// Recovery of an account whose phone holds its keys (docs/phone-keys.md, recovery). On the account side, after a passkey
/// sign-in at most ten minutes old: <c>POST /account/recovery-device/qr</c> mints the code of a recovery QR, and
/// <c>POST /account/phone-keys/freeze</c> freezes changes of the phone for 72 hours. On the device side,
/// <c>POST /sync/v1/recovery/enrol</c> makes a new iPhone the recovery device with that code (no device credential yet),
/// and <c>GET /sync/v1/recovery</c> gives the recovery seal of the current key epoch.
/// </summary>
public static class PhoneRecoveryEndpoints
{
    public static void MapPhoneRecovery(this RouteGroupBuilder account)
    {
        account.MapPost("/recovery-device/qr", QrAsync);
        account.MapPost("/phone-keys/freeze", FreezeAsync);
        account.MapDelete("/recovery", CancelOnWebAsync);
        account.MapDelete("/recovery-device", RemoveDevicesAsync);
    }

    public static void MapPhoneRecoveryDevice(this RouteGroupBuilder device)
    {
        device.MapGet("/recovery", SealAsync);
        device.MapPost("/recovery", RequestAsync);
        device.MapDelete("/recovery", CancelAsync);
    }

    /// <summary>
    /// The recovery QR's text (<c>vs-recovery</c>) and when its code expires: 403 without a passkey sign-in at most ten
    /// minutes old, 404 unless the account is a ready one whose phone holds its keys. Each call ends the code before.
    /// </summary>
    internal static async Task<IResult> QrAsync(
        RequestUser user,
        RecoveryDeviceCodes codes,
        InstanceKeys instance,
        IOptions<HostingOptions> hosting,
        TimeProvider time,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (!PasskeyStepUp.IsFresh(user, time.GetUtcNow()))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!WebOrigin.TryNormalize(hosting.Value.PublicOrigin, out var server))
        {
            return Results.Conflict();
        }

        if (await codes.IssueAsync(userId, cancellationToken) is not { } issued)
        {
            return Results.NotFound();
        }

        var fingerprint = SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, instance.QueueSigningPublicKey);
        return Results.Ok(new SetupQrView(SetupQr.Text(server, userId, issued.Code, fingerprint, SetupQr.RecoveryType), issued.ExpiresAt));
    }

    /// <summary>The new iPhone enrols with the recovery QR's code: 200 with its device; 409 while another recovery device is in use; 403 otherwise.</summary>
    internal static async Task<IResult> EnrolAsync(EnrollRequest body, RecoveryDevices devices, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (body.Code is null || body.PublicKey is null || body.SecretHash is null
            || !DevicePolicy.IsDeviceText(body.Model) || !DevicePolicy.IsDeviceText(body.OsVersion))
        {
            return Results.BadRequest();
        }

        var result = await devices.EnrolAsync(
            new Enrollment(body.Code, body.Model!, body.OsVersion!, body.PublicKey, body.SecretHash),
            cancellationToken);
        return result.Outcome switch
        {
            RecoveryDeviceOutcome.Added => Results.Ok(new EnrollView(result.DeviceId, result.ExpiresAt)),
            RecoveryDeviceOutcome.AlreadyOne => Results.Conflict(),
            _ => Results.StatusCode(StatusCodes.Status403Forbidden),
        };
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

    /// <summary>
    /// The owner cancels the waiting recovery on the web, after a passkey sign-in at most ten minutes old: once, until the
    /// pinned phone acts or a recovery is carried out (403 after that). 204; 200 with <c>takeover_open</c> when it is cancelled
    /// but its takeover could not be ruled out: the recovery device should be removed as well.
    /// </summary>
    private static async Task<IResult> CancelOnWebAsync(RequestUser user, PhoneRecoveryControls controls, TimeProvider time, CancellationToken cancellationToken) =>
        user.UserId is not { } userId ? Results.Unauthorized()
        : !RecoveryDevicePolicy.IsFresh(user.SignedInAt, time.GetUtcNow()) ? Results.StatusCode(StatusCodes.Status403Forbidden)
        : await controls.CancelAsync(userId, null, cancellationToken) is var outcome && outcome == RecoveryCancelOutcome.CancelledTakeoverOpen
            ? Results.Ok(new { reason = "takeover_open" })
            : Answer(outcome);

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
        RecoveryCancelOutcome.Cancelled or RecoveryCancelOutcome.CancelledTakeoverOpen => Results.NoContent(),
        RecoveryCancelOutcome.NotFound => Results.NotFound(),
        _ => Results.StatusCode(StatusCodes.Status403Forbidden),
    };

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
