// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Passkeys;

namespace VitalStream.Web.Sync;

/// <summary>
/// The account's passkeys for its pinned phone, the authority while the keys are on it: <c>GET /sync/v1/passkeys</c> lists
/// them, <c>POST /sync/v1/passkeys/{id}/removal</c> <c>{atMs, signature}</c> removes one with
/// the pinned upload key's signature over the removal (the app opens that key with Face ID) and ends its sessions. 409 for
/// the last one; 403 for any other device, or without a valid signature from the last five minutes; 404 while the server
/// holds the keys. See docs/phone-keys.md, passkeys.
/// </summary>
public static class PasskeyDeviceEndpoints
{
    public static void MapPasskeysForPhone(this RouteGroupBuilder device)
    {
        device.MapGet("/passkeys", ListAsync);
        device.MapPost("/passkeys/{id:guid}/removal", RemoveAsync);
    }

    private static async Task<IResult> ListAsync(DeviceCaller caller, PasskeyManagement passkeys, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        return await passkeys.ListForPhoneAsync(caller.UserId, caller.DeviceId, cancellationToken) is { } listed
            ? Results.Ok(listed)
            : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> RemoveAsync(
        Guid id, PasskeyRemovalBody? body, DeviceCaller caller, PasskeyManagement passkeys, CancellationToken cancellationToken) =>
        body is null ? Results.BadRequest()
        : await passkeys.RemoveAsync(caller.UserId, id, new PhoneRemoval(caller.DeviceId, body.AtMs, body.Signature), cancellationToken) switch
        {
            PasskeyRemoval.Removed => Results.NoContent(),
            PasskeyRemoval.LastOne => Results.Conflict(),
            PasskeyRemoval.PhoneDecides => Results.StatusCode(StatusCodes.Status403Forbidden),
            _ => Results.NotFound(),
        };
}
