// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Sync;

namespace VitalStream.Web.Sync;

/// <summary>
/// <c>/sync/v1/phone-manifest</c>, for accounts whose phone holds the keys (<see cref="KeyAuthority.Phone"/>) only; every
/// other account gets 404, so nothing here changes an account that did not opt in. See docs/phone-keys.md.
/// </summary>
public static class PhoneManifestEndpoints
{
    public static void MapPhoneManifests(this RouteGroupBuilder device)
    {
        device.MapGet("/phone-manifest", GetAsync);
    }

    /// <summary>
    /// The signed "no manifest" answer, given only when the database holds no manifest and the anchor agrees
    /// (<see cref="ManifestAnchors.HoldsNoManifest"/>); 503 when the anchor vouches for a manifest the database lacks.
    /// An account that still has server-made keys gets 409: moving it to phone keys comes with the recovery path.
    /// </summary>
    private static async Task<IResult> GetAsync(
        DeviceCaller caller,
        BoundContextFactory contexts,
        InstanceKeys instance,
        ManifestAnchors anchors,
        HttpContext http,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        await using var context = contexts.For(caller.UserId);
        var account = await context.Users.Select(u => new { u.KeyAuthority, u.Manifest }).SingleAsync(cancellationToken);
        if (account.KeyAuthority != KeyAuthority.Phone)
        {
            return Results.NotFound();
        }

        if (account.Manifest is not null)
        {
            return Results.Conflict();
        }

        if (!anchors.HoldsNoManifest(caller.UserId))
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var issuedAt = time.GetUtcNow().ToUnixTimeMilliseconds();
        var signature = NoManifestStatement.Sign(instance.QueueSigningKey, caller.UserId, issuedAt);
        return Results.Ok(new PhoneManifestView(null, issuedAt, signature));
    }
}
