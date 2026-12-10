// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Authentication.Sessions;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Hosting;
using VitalStream.Web.Sync;

namespace VitalStream.Web.PhoneSetup;

/// <summary>
/// Setup under phone keys (docs/phone-keys.md): <c>POST /account/setup/qr</c> mints a setup code for the QR, for a session
/// with a passkey sign-in at most 10 minutes old on an account that waits for its phone, and
/// <c>POST /sync/v1/setup/enrol</c> enrols the phone with it. Both answer 404 while <see cref="PhoneSetupOptions.Enabled"/>
/// is off.
/// </summary>
public static class PhoneSetupEndpoints
{
    public static void MapPhoneSetup(this RouteGroupBuilder account)
    {
        account.MapPost("/setup/qr", QrAsync);
    }

    internal static async Task<IResult> QrAsync(
        RequestUser user,
        PhoneSetupCodes codes,
        InstanceKeys instance,
        IOptions<PhoneSetupOptions> options,
        IOptions<HostingOptions> hosting,
        TimeProvider time,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!options.Value.Enabled)
        {
            return Results.NotFound();
        }

        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (!PasskeyStepUp.IsFresh(user, time.GetUtcNow()))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!WebOrigin.TryNormalize(hosting.Value.PublicOrigin, out var server)
            || await codes.IssueAsync(userId, cancellationToken) is not { } issued)
        {
            return Results.Conflict();
        }

        var fingerprint = SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, instance.QueueSigningPublicKey);
        return Results.Ok(new SetupQrView(SetupQr.Text(server, userId, issued.Code, fingerprint), issued.ExpiresAt));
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
}
