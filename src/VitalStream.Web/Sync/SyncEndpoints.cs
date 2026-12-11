// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Sync;
using VitalStream.Web.Devices;
using VitalStream.Web.Identity;
using VitalStream.Web.Limits;
using VitalStream.Web.PhoneMoves;
using VitalStream.Web.PhoneRecovery;
using VitalStream.Web.PhoneSetup;

namespace VitalStream.Web.Sync;

/// <summary>
/// <c>/sync/v1</c>: enrollment with a pairing code, and, with a device credential, the key manifest, upload, the write
/// queue, the notice feed, confirming the device after a reset, unpairing itself and cancelling a pending reset or
/// account deletion. Every database context is bound to the device's account, never to a session.
/// </summary>
public static class SyncEndpoints
{
    public static void MapVitalStreamSyncEndpoints(this WebApplication app)
    {
        var limiters = app.Services.GetRequiredService<IdentityLimiters>();
        var sync = app.MapGroup(SyncPaths.Version);
        sync.MapPost("/devices", EnrollAsync).AddEndpointFilter(new ClientBudgetFilter(limiters.Enrollments, exemptSignedInReads: false));
        sync.MapPost("/setup/enrol", PhoneSetupDeviceEndpoints.EnrolAsync)
            .AddEndpointFilter(new ClientBudgetFilter(limiters.Enrollments, exemptSignedInReads: false));
        sync.MapPost("/recovery/enrol", PhoneRecoveryEndpoints.EnrolAsync)
            .AddEndpointFilter(new ClientBudgetFilter(limiters.Enrollments, exemptSignedInReads: false));

        // Authenticated by DeviceAuthMiddleware before anything here runs.
        var device = sync.MapGroup(string.Empty);
        device.MapGet("/manifest", ManifestAsync);
        device.MapPhoneManifests();
        device.MapPhoneMoveDevice();
        device.MapPhoneRecoveryDevice();
        device.MapPhoneSetupDevice();
        device.MapBrowserGrants();
        device.MapCredentialGrants();
        device.MapGet("/notices", NoticesAsync);
        device.MapPasskeysForPhone();
        device.MapPhoneHandoff();
        device.MapPost("/device/confirm", ConfirmAsync);
        device.MapUploads();
        device.MapHistory();
        device.MapSyncWrites();
        device.MapPushToken(app.Services);
        device.MapDelete("/device", UnpairSelfAsync);
        device.MapDelete("/reset", CancelResetAsync);
        device.MapDelete("/deletion", CancelDeletionAsync);
    }

    private static async Task<IResult> EnrollAsync(EnrollRequest body, DeviceEnrollment enrollment, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (body.Code is null || body.PublicKey is null || body.SecretHash is null
            || !DevicePolicy.IsDeviceText(body.Model) || !DevicePolicy.IsDeviceText(body.OsVersion))
        {
            return Results.BadRequest();
        }

        var result = await enrollment.EnrollAsync(
            new Enrollment(body.Code, body.Model!, body.OsVersion!, body.PublicKey, body.SecretHash),
            cancellationToken);
        return result.Outcome switch
        {
            EnrollmentOutcome.Enrolled => Results.Ok(new EnrollView(result.DeviceId, result.ExpiresAt)),
            EnrollmentOutcome.TooManyDevices => Results.Conflict(),
            _ => Results.StatusCode(StatusCodes.Status403Forbidden),
        };
    }

    private static async Task<IResult> ManifestAsync(
        DeviceCaller caller,
        BoundContextFactory contexts,
        InstanceKeys instance,
        ManifestAnchors anchors,
        IOptions<PhoneMoveOptions> moves,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        // Moved to phone keys through this server, for good: whatever the database says, no server manifest is served.
        if (anchors.IsMoved(caller.UserId))
        {
            return Results.StatusCode(StatusCodes.Status410Gone);
        }

        await using var context = contexts.For(caller.UserId);
        var account = await context.Users.Select(u => new { u.Manifest, u.KeyAuthority }).SingleAsync(cancellationToken);

        // Also between the switch's commit and the anchor's record of it: an account whose phone holds the keys has none.
        if (account.KeyAuthority == KeyAuthority.Phone)
        {
            return Results.StatusCode(StatusCodes.Status410Gone);
        }

        var manifest = account.Manifest;
        if (manifest is null)
        {
            return Results.Conflict();
        }

        // The database holds a manifest older than one this server signed (rolled back or restored): vouch for nothing.
        if (anchors.Check(caller.UserId, manifest) is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var issuedAt = time.GetUtcNow().ToUnixTimeMilliseconds();
        var signature = SyncFreshness.Sign(instance.QueueSigningKey, caller.UserId, manifest, issuedAt);
        return Results.Ok(new ManifestView(manifest, issuedAt, signature, moves.Value.Allows(caller.UserId)));
    }

    private static async Task<IResult> NoticesAsync(DeviceCaller caller, BoundContextFactory contexts, ManifestAnchors anchors, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(caller.UserId);
        return Results.Ok(await NoticeEndpoints.FeedAsync(context, anchors, cancellationToken));
    }

    private static async Task<IResult> ConfirmAsync(DeviceCaller caller, DeviceConfirmation confirmation, CancellationToken cancellationToken) =>
        await confirmation.ConfirmAsync(caller.UserId, caller.DeviceId, cancellationToken) ? Results.NoContent() : Results.Conflict();

    private static async Task<IResult> UnpairSelfAsync(DeviceCaller caller, DeviceUnpairing unpairing, CancellationToken cancellationToken) =>
        DeviceEndpoints.ToResult(await unpairing.UnpairAsync(caller.UserId, caller.DeviceId, NoticeKind.DeviceUnpaired, cancellationToken));

    private static async Task<IResult> CancelResetAsync(DeviceCaller caller, AccountReset reset, CancellationToken cancellationToken) =>
        await reset.CancelAsync(caller.UserId, cancellationToken) ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> CancelDeletionAsync(DeviceCaller caller, AccountDeletion deletion, CancellationToken cancellationToken) =>
        await deletion.CancelAsync(caller.UserId, cancellationToken) ? Results.NoContent() : Results.NotFound();
}
