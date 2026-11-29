// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passphrases;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;

namespace VitalStream.Web.Identity;

/// <summary>
/// Changes to an unlocked account's keys. Both need the passphrase typed within the last 10 minutes
/// (<see cref="UnlockEndpoints.RequireRecentPassphrase"/>): a sign-in alone is not enough. Refusals are bare statuses.
/// </summary>
public static class KeyLifecycleEndpoints
{
    public static void MapKeyLifecycle(this RouteGroupBuilder account)
    {
        account.MapGet("/passphrase/offer", Offer);
        account.MapPost("/passphrase", ChangeAsync).RequireRecentPassphrase();
        account.MapPost("/groups/{group}/rotate", RotateGroupAsync).RequireRecentPassphrase();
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

    internal static async Task<IResult> ChangeAsync(
        HttpContext http,
        PassphraseChangeRequest body,
        RequestUser user,
        PassphraseChange change,
        KdfQueue queue,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!PassphrasePolicy.IsWellFormed(body.Passphrase))
        {
            return Results.BadRequest();
        }

        var outcome = await change.ChangeAsync(user.UserId!.Value, user.SessionId!.Value, body.Passphrase, body.OfferToken, cancellationToken);
        return outcome switch
        {
            PassphraseChangeOutcome.Changed => Results.NoContent(),
            PassphraseChangeOutcome.TooWeak => Results.UnprocessableEntity(),
            PassphraseChangeOutcome.AccountBusy => AccountSetupEndpoints.QueueRefusal(http, KdfQueueStatus.AccountBusy, queue),
            PassphraseChangeOutcome.TimedOut => AccountSetupEndpoints.QueueRefusal(http, KdfQueueStatus.TimedOut, queue),
            _ => Results.Conflict(),
        };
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
