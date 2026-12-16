// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Devices;

/// <summary>
/// The account's phones from a session: listing them, and unpairing one (a stolen phone, say), which needs the owner's
/// passkey step-up (<see cref="OwnerStepUpFilter"/>) whoever holds the keys. The phone that holds the keys is unpaired only
/// after 24 hours, unless it refuses (<see cref="KeyPhoneUnpairs"/>). A phone pairs by its setup or recovery QR.
/// </summary>
public static class DeviceEndpoints
{
    public static void MapDevices(this RouteGroupBuilder account)
    {
        account.MapGet("/devices", ListAsync);
        account.MapDelete("/devices/{id:guid}", UnpairAsync).RequireOwnerStepUp();
    }

    /// <summary>
    /// The answer to an unpairing: 204 also for a repeat; 202 with <c>dueAt</c> when it is held; 409 for the last device
    /// while a reset or deletion is pending, 409 <c>recovery_pending</c> while a recovery waits,
    /// and 409 <c>unpair_pending</c> while a held unpairing of another phone waits.
    /// </summary>
    internal static IResult ToResult(UnpairOutcome outcome, DateTimeOffset? dueAt = null) => outcome switch
    {
        UnpairOutcome.Unpaired or UnpairOutcome.AlreadyUnpaired => Results.NoContent(),
        UnpairOutcome.Held => Results.Json(new UnpairView(DueAt: dueAt), statusCode: StatusCodes.Status202Accepted),
        UnpairOutcome.LastCanceller => Results.Conflict(),
        UnpairOutcome.RecoveryWaits => Results.Conflict(new UnpairView(Reason: UnpairView.RecoveryPending)),
        UnpairOutcome.UnpairWaits => Results.Conflict(new UnpairView(Reason: UnpairView.UnpairPending)),
        _ => Results.NotFound(),
    };

    internal static async Task<IResult> ListAsync(
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            return Results.Unauthorized();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var devices = await context.Devices.AsNoTracking()
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new DeviceView(d.Id, d.Model, d.OsVersion, d.CreatedAt, d.ExpiresAt, d.RevokedAt, d.NeedsReconfirm))
            .ToListAsync(cancellationToken);
        return Results.Ok(devices);
    }

    internal static async Task<IResult> UnpairAsync(Guid id, RequestUser user, KeyPhoneUnpairs unpairs, CancellationToken cancellationToken)
    {
        var userId = user.UserId!.Value;
        var outcome = await unpairs.FromWebAsync(userId, id, cancellationToken);
        return ToResult(outcome, unpairs.DueAt(userId, id));
    }
}
