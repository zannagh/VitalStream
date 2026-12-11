// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Sessions;
using VitalStream.Authentication.Uploads;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Devices;

/// <summary>
/// The owner's controls over what a device did to the data: discard its uploads since a time, and confirm its deletes
/// waiting over the cap. Both destroy data, so they need the owner's step-up (<see cref="OwnerStepUpFilter"/>).
/// Confirming only marks rows deleted and needs no key, so it works whoever holds the keys.
/// </summary>
public static class DeviceDataEndpoints
{
    public static void MapDeviceData(this RouteGroupBuilder account)
    {
        account.MapPost("/devices/{id:guid}/discard", DiscardAsync).RequireServerKeysAndStepUp();
        account.MapGet("/devices/{id:guid}/pending-deletes", PendingAsync);
        account.MapPost("/devices/{id:guid}/pending-deletes/confirm", ConfirmAsync).RequireOwnerStepUp();
    }

    internal static async Task<IResult> ConfirmAsync(Guid id, RequestUser user, OwnerDeletes owner, CancellationToken cancellationToken) =>
        Results.Ok(new { deleted = await owner.ConfirmPendingAsync(user.UserId!.Value, id, cancellationToken) });

    private static async Task<IResult> DiscardAsync(Guid id, SinceRequest body, RequestUser user, OwnerDeletes owner, CancellationToken cancellationToken) =>
        Results.Ok(new { discarded = await owner.DiscardAsync(user.UserId!.Value, id, body.Since, cancellationToken) });

    private static async Task<IResult> PendingAsync(Guid id, RequestUser user, OwnerDeletes owner, CancellationToken cancellationToken) =>
        user.UserId is { } userId
            ? Results.Ok(new { pending = await owner.PendingCountAsync(userId, id, cancellationToken) })
            : Results.Unauthorized();
}
