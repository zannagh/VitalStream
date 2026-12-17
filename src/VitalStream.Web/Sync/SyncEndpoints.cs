// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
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

        // No account has a server-signed manifest any more: its phone holds the keys.
        device.MapGet("/manifest", () => Results.StatusCode(StatusCodes.Status410Gone));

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
