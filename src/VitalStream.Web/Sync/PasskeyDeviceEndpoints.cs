// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Passkeys;

namespace VitalStream.Web.Sync;

/// <summary>
/// The account's passkeys for its pinned phone, the authority while the keys are on it: <c>GET /sync/v1/passkeys</c> lists
/// them, <c>DELETE /sync/v1/passkeys/{id}</c> removes one (the app asks for Face ID first) and ends its sessions. 409 for
/// the last one; 403 for any other device; 404 while the server holds the keys. See docs/phone-keys.md, passkeys.
/// </summary>
public static class PasskeyDeviceEndpoints
{
    public static void MapPasskeysForPhone(this RouteGroupBuilder device)
    {
        device.MapGet("/passkeys", ListAsync);
        device.MapDelete("/passkeys/{id:guid}", RemoveAsync);
    }

    private static async Task<IResult> ListAsync(DeviceCaller caller, PasskeyManagement passkeys, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        return await passkeys.ListForPhoneAsync(caller.UserId, caller.DeviceId, cancellationToken) is { } listed
            ? Results.Ok(listed)
            : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> RemoveAsync(Guid id, DeviceCaller caller, PasskeyManagement passkeys, CancellationToken cancellationToken) =>
        await passkeys.RemoveAsync(caller.UserId, id, caller.DeviceId, cancellationToken) switch
        {
            PasskeyRemoval.Removed => Results.NoContent(),
            PasskeyRemoval.LastOne => Results.Conflict(),
            PasskeyRemoval.PhoneDecides => Results.StatusCode(StatusCodes.Status403Forbidden),
            _ => Results.NotFound(),
        };
}
