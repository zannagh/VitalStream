// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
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
/// <c>/sync/v1</c>: enrolment with a setup or recovery code, and, with a device credential, the key manifest, upload, the
/// write queue, the notice feed, unpairing itself, refusing a held unpairing and cancelling a pending reset or account deletion. Every database context is bound to the device's account, never to a session.
/// </summary>
public static class SyncEndpoints
{
    public static void MapVitalStreamSyncEndpoints(this WebApplication app)
    {
        var limiters = app.Services.GetRequiredService<IdentityLimiters>();
        var sync = app.MapGroup(SyncPaths.Version);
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
        device.MapUploads();
        device.MapHistory();
        device.MapSyncWrites();
        device.MapPushToken(app.Services);
        device.MapDelete("/device", UnpairSelfAsync);
        device.MapDelete("/unpairing", RefuseUnpairAsync);
        device.MapDelete("/reset", CancelResetAsync);
        device.MapDelete("/deletion", CancelDeletionAsync);
    }

    private static async Task<IResult> ManifestAsync(
        DeviceCaller caller,
        BoundContextFactory contexts,
        InstanceKeys instance,
        ManifestAnchors anchors,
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
        return Results.Ok(new ManifestView(manifest, issuedAt, signature));
    }

    private static async Task<IResult> NoticesAsync(DeviceCaller caller, BoundContextFactory contexts, ManifestAnchors anchors, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(caller.UserId);
        return Results.Ok(await NoticeEndpoints.FeedAsync(context, anchors, cancellationToken, caller.DeviceId));
    }

    private static async Task<IResult> UnpairSelfAsync(DeviceCaller caller, DeviceUnpairing unpairing, CancellationToken cancellationToken) =>
        DeviceEndpoints.ToResult(await unpairing.UnpairAsync(caller.UserId, caller.DeviceId, NoticeKind.DeviceUnpaired, cancellationToken));

    // The phone that holds the keys refuses its unpairing asked on the web (the app asks for Face ID or the passcode first).
    private static async Task<IResult> RefuseUnpairAsync(DeviceCaller caller, KeyPhoneUnpairs unpairs, CancellationToken cancellationToken) =>
        await unpairs.RefuseAsync(caller.UserId, caller.DeviceId, cancellationToken) ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> CancelResetAsync(DeviceCaller caller, AccountReset reset, CancellationToken cancellationToken) =>
        await reset.CancelAsync(caller.UserId, cancellationToken) ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> CancelDeletionAsync(DeviceCaller caller, AccountDeletion deletion, CancellationToken cancellationToken) =>
        await deletion.CancelAsync(caller.UserId, cancellationToken) ? Results.NoContent() : Results.NotFound();
}
