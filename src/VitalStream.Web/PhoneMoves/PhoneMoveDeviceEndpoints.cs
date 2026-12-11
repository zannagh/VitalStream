// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.PhoneMoves;
using VitalStream.Web.Sync;

namespace VitalStream.Web.PhoneMoves;

/// <summary>
/// <c>/sync/v1/phone-move/head</c>: the account's newest phone manifest, which the phone asks for to settle a key change
/// whose reply was lost. No new move to phone keys starts any more; see docs/phone-keys.md.
/// </summary>
public static class PhoneMoveDeviceEndpoints
{
    public static void MapPhoneMoveDevice(this RouteGroupBuilder device)
    {
        device.MapGet("/phone-move/head", HeadAsync);
    }

    /// <summary>
    /// The account's newest phone manifest, for the phone that holds the keys: after a lost reply to a key change it
    /// confirms that change if this is it. 404 for any other phone, or while the account holds server keys.
    /// </summary>
    private static async Task<IResult> HeadAsync(
        DeviceCaller caller,
        PhoneMoveHead heads,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var head = await heads.FindAsync(caller.UserId, caller.DeviceId, cancellationToken);
        return head is null ? Results.NotFound() : Results.Ok(new PhoneManifestReceipt(head.Counter, head.Hash));
    }
}
