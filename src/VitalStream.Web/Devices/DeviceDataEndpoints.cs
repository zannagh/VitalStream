// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Sessions;
using VitalStream.Authentication.Uploads;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Devices;

/// <summary>
/// The owner's control over what a device did to the data: confirm its deletes waiting over the cap. It destroys data,
/// so it needs the owner's step-up (<see cref="OwnerStepUpFilter"/>). It only marks rows deleted and needs no key.
/// </summary>
public static class DeviceDataEndpoints
{
    public static void MapDeviceData(this RouteGroupBuilder account)
    {
        account.MapGet("/devices/{id:guid}/pending-deletes", PendingAsync);
        account.MapPost("/devices/{id:guid}/pending-deletes/confirm", ConfirmAsync).RequireOwnerStepUp();
    }

    internal static async Task<IResult> ConfirmAsync(Guid id, RequestUser user, OwnerDeletes owner, CancellationToken cancellationToken) =>
        Results.Ok(new { deleted = await owner.ConfirmPendingAsync(user.UserId!.Value, id, cancellationToken) });

    private static async Task<IResult> PendingAsync(Guid id, RequestUser user, OwnerDeletes owner, CancellationToken cancellationToken) =>
        user.UserId is { } userId
            ? Results.Ok(new { pending = await owner.PendingCountAsync(userId, id, cancellationToken) })
            : Results.Unauthorized();
}
