// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passphrases;
using VitalStream.Authentication.Sessions;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Identity;

/// <summary>
/// Unlocking with the passphrase, locking, and the state of both. Unlock is limited per client (every attempt) and per
/// account (wrong passphrases), on top of the Argon2id queue; a refusal never says more than its status.
/// </summary>
public static class UnlockEndpoints
{
    public static void MapUnlock(this RouteGroupBuilder account)
    {
        account.MapGet("/unlock", View);
        account.MapPost("/unlock", UnlockAsync);
        account.MapPost("/lock", Lock);
    }

    /// <summary>Puts an endpoint behind the step-up check (see <see cref="RecentPassphraseFilter"/>).</summary>
    public static RouteHandlerBuilder RequireRecentPassphrase(this RouteHandlerBuilder endpoint) =>
        endpoint.AddEndpointFilter(new RecentPassphraseFilter());

    /// <summary>Puts an endpoint behind the owner's step-up (see <see cref="OwnerStepUpFilter"/>).</summary>
    public static RouteHandlerBuilder RequireOwnerStepUp(this RouteHandlerBuilder endpoint) =>
        endpoint.AddEndpointFilter(new OwnerStepUpFilter());

    /// <summary>Maps a queue refusal: the account already has a job (429), or the server is busy (503).</summary>
    public static IResult QueueRefusal(HttpContext http, KdfQueueStatus status, KdfQueue queue)
    {
        if (status == KdfQueueStatus.AccountBusy)
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        http.Response.Headers.RetryAfter = ((int)queue.WaitBudget.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    internal static IResult Lock(RequestUser user, KeyVault vault)
    {
        if (user.SessionId is not { } sessionId)
        {
            return Results.Unauthorized();
        }

        vault.Lock(sessionId);
        return Results.NoContent();
    }

    internal static async Task<IResult> UnlockAsync(
        HttpContext http,
        UnlockRequest body,
        RequestUser user,
        IdentityLimiters limiters,
        PassphraseUnlock unlock,
        KdfQueue queue,
        PhoneKeyedAccount phoneKeyed,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (await phoneKeyed.IsAsync(cancellationToken))
        {
            return PhoneKeysRefusal.Result();
        }

        if (user.UserId is not { } userId || user.SessionId is not { } sessionId)
        {
            return Results.Unauthorized();
        }

        if (!PassphrasePolicy.IsWellFormed(body.Passphrase))
        {
            return Results.BadRequest();
        }

        // The client is charged last, so requests refused for the account do not use up a shared address's budget.
        var account = IdentityLimiters.AccountKey(userId);
        if (!limiters.UnlockFailures.HasPermit(account) || !limiters.UnlockAttempts.TryAcquire(ClientKey.For(http.Connection.RemoteIpAddress)))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var outcome = await unlock.UnlockAsync(
            userId,
            sessionId,
            body.Passphrase,
            () => limiters.UnlockFailures.HasPermit(account),
            () => limiters.UnlockFailures.TryAcquire(account),
            cancellationToken);
        return outcome switch
        {
            UnlockOutcome.Unlocked => Results.NoContent(),
            UnlockOutcome.WrongPassphrase => Results.StatusCode(StatusCodes.Status403Forbidden),
            UnlockOutcome.AccountLimited => Results.StatusCode(StatusCodes.Status429TooManyRequests),
            UnlockOutcome.AccountBusy => QueueRefusal(http, KdfQueueStatus.AccountBusy, queue),
            UnlockOutcome.TimedOut => QueueRefusal(http, KdfQueueStatus.TimedOut, queue),
            _ => Results.Conflict(),
        };
    }

    private static IResult View(RequestUser user, KeyVault vault)
    {
        if (user.UserId is not { } userId || user.SessionId is not { } sessionId)
        {
            return Results.Unauthorized();
        }

        return Results.Ok(new UnlockView(vault.IsUnlocked(sessionId, userId), vault.HasRecentPassphrase(sessionId, userId)));
    }
}
