// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;
using VitalStream.Authentication.Uploads;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Devices;

/// <summary>
/// The owner's controls over what a device did to the data: restore its deletes since a time, discard its uploads since a
/// time, and confirm or drop its deletes waiting over the cap. Discarding and confirming destroy data, so they need the
/// owner's step-up (<see cref="OwnerStepUpFilter"/>); restoring and dropping only undo a device's action and need an unlocked session.
/// </summary>
public static class DeviceDataEndpoints
{
    public static void MapDeviceData(this RouteGroupBuilder account)
    {
        account.MapPost("/devices/{id:guid}/restore", RestoreAsync);
        account.MapPost("/devices/{id:guid}/discard", DiscardAsync).RequireServerKeysAndStepUp();
        account.MapGet("/devices/{id:guid}/pending-deletes", PendingAsync);
        account.MapPost("/devices/{id:guid}/pending-deletes/confirm", ConfirmAsync).RequireServerKeysAndStepUp();
        account.MapDelete("/devices/{id:guid}/pending-deletes", DropAsync);
    }

    private static async Task<IResult> RestoreAsync(Guid id, SinceRequest body, RequestUser user, KeyVault vault, OwnerDeletes owner, CancellationToken cancellationToken) =>
        Unlocked(user, vault) is { } userId
            ? Results.Ok(new { restored = await owner.RestoreAsync(userId, id, body.Since, cancellationToken) })
            : Results.StatusCode(StatusCodes.Status403Forbidden);

    private static async Task<IResult> DiscardAsync(Guid id, SinceRequest body, RequestUser user, OwnerDeletes owner, CancellationToken cancellationToken) =>
        Results.Ok(new { discarded = await owner.DiscardAsync(user.UserId!.Value, id, body.Since, cancellationToken) });

    private static async Task<IResult> PendingAsync(Guid id, RequestUser user, OwnerDeletes owner, CancellationToken cancellationToken) =>
        user.UserId is { } userId
            ? Results.Ok(new { pending = await owner.PendingCountAsync(userId, id, cancellationToken) })
            : Results.Unauthorized();

    private static async Task<IResult> ConfirmAsync(Guid id, RequestUser user, OwnerDeletes owner, CancellationToken cancellationToken) =>
        Results.Ok(new { deleted = await owner.ConfirmPendingAsync(user.UserId!.Value, id, cancellationToken) });

    private static async Task<IResult> DropAsync(Guid id, RequestUser user, KeyVault vault, OwnerDeletes owner, CancellationToken cancellationToken) =>
        Unlocked(user, vault) is { } userId
            ? Results.Ok(new { dropped = await owner.DropPendingAsync(userId, id, cancellationToken) })
            : Results.StatusCode(StatusCodes.Status403Forbidden);

    private static Guid? Unlocked(RequestUser user, KeyVault vault) =>
        user is { UserId: { } userId, SessionId: { } sessionId } && vault.IsUnlocked(sessionId, userId) ? userId : null;
}
