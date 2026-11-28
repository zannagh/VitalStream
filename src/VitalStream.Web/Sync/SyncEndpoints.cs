// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Web.Devices;
using VitalStream.Web.Identity;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Sync;

/// <summary>
/// <c>/sync/v1</c>: enrollment with a pairing code, and, with a device credential, the notice feed, unpairing itself and
/// cancelling a pending reset. Every database context is bound to the device's account, never to a session.
/// </summary>
public static class SyncEndpoints
{
    public static void MapVitalStreamSyncEndpoints(this WebApplication app)
    {
        var limiters = app.Services.GetRequiredService<IdentityLimiters>();
        var sync = app.MapGroup(SyncPaths.Version);
        sync.MapPost("/devices", EnrollAsync).AddEndpointFilter(new ClientBudgetFilter(limiters.Enrollments, exemptSignedInReads: false));

        // Authenticated by DeviceAuthMiddleware before anything here runs.
        var device = sync.MapGroup(string.Empty);
        device.MapGet("/notices", NoticesAsync);
        device.MapDelete("/device", UnpairSelfAsync);
        device.MapDelete("/reset", CancelResetAsync);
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

    private static async Task<IResult> NoticesAsync(DeviceCaller caller, BoundContextFactory contexts, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(caller.UserId);
        return Results.Ok(await NoticeEndpoints.FeedAsync(context, cancellationToken));
    }

    private static async Task<IResult> UnpairSelfAsync(DeviceCaller caller, DeviceUnpairing unpairing, CancellationToken cancellationToken) =>
        DeviceEndpoints.ToResult(await unpairing.UnpairAsync(caller.UserId, caller.DeviceId, NoticeKind.DeviceUnpaired, cancellationToken));

    private static async Task<IResult> CancelResetAsync(DeviceCaller caller, AccountReset reset, CancellationToken cancellationToken) =>
        await reset.CancelAsync(caller.UserId, cancellationToken) ? Results.NoContent() : Results.NotFound();
}
