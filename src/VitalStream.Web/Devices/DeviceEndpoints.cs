// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Devices;

/// <summary>
/// The account's phones from a session: listing them, and unpairing one (a stolen phone, say), which needs the owner's
/// passkey step-up (<see cref="OwnerStepUpFilter"/>) whoever holds the keys. A phone pairs by its setup or recovery QR.
/// </summary>
public static class DeviceEndpoints
{
    public static void MapDevices(this RouteGroupBuilder account)
    {
        account.MapGet("/devices", ListAsync);
        account.MapDelete("/devices/{id:guid}", UnpairAsync).RequireOwnerStepUp();
    }

    /// <summary>The answer to an unpairing: 204 also for a repeat, 409 for the last device while a reset or deletion is pending.</summary>
    internal static IResult ToResult(UnpairOutcome outcome) => outcome switch
    {
        UnpairOutcome.Unpaired or UnpairOutcome.AlreadyUnpaired => Results.NoContent(),
        UnpairOutcome.LastCanceller => Results.Conflict(),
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

    internal static async Task<IResult> UnpairAsync(Guid id, RequestUser user, DeviceUnpairing unpairing, CancellationToken cancellationToken)
    {
        var outcome = await unpairing.UnpairAsync(user.UserId!.Value, id, NoticeKind.DeviceUnpaired, cancellationToken);
        return ToResult(outcome);
    }
}
