// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Context;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Identity;

/// <summary>
/// Deleting the stored context data (location points and device events). It needs no key, only the owner's step-up
/// (<see cref="OwnerStepUpFilter"/>), so an account whose phone holds the keys may delete too; the phone alone turns the
/// data on and off. Refusals are bare statuses.
/// </summary>
public static class ContextEndpoints
{
    public static void MapContextData(this RouteGroupBuilder account) =>
        account.MapPost("/context/delete", DeleteAsync).RequireOwnerStepUp();

    internal static async Task<IResult> DeleteAsync(RequestUser user, ContextData context, CancellationToken cancellationToken) =>
        Results.Ok(new ContextDeleted(await context.DeleteStoredAsync(user.UserId!.Value, cancellationToken)));
}
