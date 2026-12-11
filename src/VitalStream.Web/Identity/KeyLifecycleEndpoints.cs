// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passphrases;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;

namespace VitalStream.Web.Identity;

/// <summary>
/// A passphrase to offer for a full rotation or a recovery, and a new key for one data group of an unlocked account. The
/// group rotation needs the owner's step-up (<see cref="OwnerStepUpFilter"/>). Refusals are bare statuses.
/// </summary>
public static class KeyLifecycleEndpoints
{
    public static void MapKeyLifecycle(this RouteGroupBuilder account)
    {
        account.MapGet("/passphrase/offer", Offer);
        account.MapPost("/groups/{group}/rotate", RotateGroupAsync).RequireOwnerStepUp();
    }

    internal static IResult Offer(HttpContext http, RequestUser user, PassphraseOffers offers)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        var (passphrase, token) = offers.Offer(userId);
        return Results.Ok(new PassphraseOfferView(passphrase, token));
    }

    internal static async Task<IResult> RotateGroupAsync(
        string group,
        RequestUser user,
        KeyManifestUpdates manifests,
        CancellationToken cancellationToken)
    {
        if (!TypeGroupNames.TryParse(group, out var parsed))
        {
            return Results.NotFound();
        }

        return await manifests.RotateGroupAsync(user.UserId!.Value, user.SessionId!.Value, parsed, cancellationToken)
            ? Results.NoContent()
            : Results.Conflict();
    }
}
