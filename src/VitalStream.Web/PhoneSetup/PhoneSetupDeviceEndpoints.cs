// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Web.Sync;

namespace VitalStream.Web.PhoneSetup;

/// <summary>
/// The phone's side of setup under phone keys (docs/phone-keys.md): <c>POST /sync/v1/setup/enrol</c> with the code from the
/// setup QR (no device credential yet), and <c>POST /sync/v1/setup/complete</c> with the genesis, its key seals and the
/// recovery seal. Both answer 404 while <see cref="PhoneSetupOptions.Enabled"/> is off.
/// </summary>
public static class PhoneSetupDeviceEndpoints
{
    public static void MapPhoneSetupDevice(this RouteGroupBuilder device)
    {
        device.MapPost("/setup/complete", CompleteAsync);
    }

    internal static async Task<IResult> EnrolAsync(
        EnrollRequest body,
        PhoneSetupEnrollment enrollment,
        IOptions<PhoneSetupOptions> options,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!options.Value.Enabled)
        {
            return Results.NotFound();
        }

        if (body.Code is null || body.PublicKey is null || body.SecretHash is null
            || !DevicePolicy.IsDeviceText(body.Model) || !DevicePolicy.IsDeviceText(body.OsVersion))
        {
            return Results.BadRequest();
        }

        var result = await enrollment.EnrolAsync(
            new Enrollment(body.Code, body.Model!, body.OsVersion!, body.PublicKey, body.SecretHash),
            cancellationToken);
        return result.Outcome == EnrollmentOutcome.Enrolled
            ? Results.Ok(new EnrollView(result.DeviceId, result.ExpiresAt))
            : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    internal static async Task<IResult> CompleteAsync(
        SetupCompleteBody body,
        DeviceCaller caller,
        PhoneSetupCompletion completion,
        IOptions<PhoneSetupOptions> options,
        CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            return Results.NotFound();
        }

        var result = await completion.CompleteAsync(
            caller.UserId, caller.DeviceId, body.Manifest, body.Seals, body.Recovery, cancellationToken);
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
