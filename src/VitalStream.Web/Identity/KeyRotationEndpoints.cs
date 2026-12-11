// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passphrases;
using VitalStream.Authentication.Sessions;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Identity;

/// <summary>
/// Full rotation (<c>POST /account/keys/rotate</c>, the passphrase may have leaked: needs the owner's step-up) and
/// recovery (<c>POST /account/recover</c>, the passphrase is lost: needs the recovery code and a passkey sign-in within
/// 10 minutes). Both answer with a new recovery code, shown once, and save nothing until
/// <c>POST /account/keys/confirm</c> receives its last group. Every answer is <c>no-store</c>.
/// </summary>
public static class KeyRotationEndpoints
{
    public static void MapKeyRotation(this RouteGroupBuilder account)
    {
        account.MapPost("/keys/rotate", RotateAsync).RequireOwnerStepUp();
        account.MapPost("/recover", RecoverAsync);
        account.MapPost("/keys/confirm", ConfirmAsync);
    }

    internal static async Task<IResult> RotateAsync(
        HttpContext http,
        PassphraseChangeRequest body,
        RequestUser user,
        KeyRotations rotations,
        KdfQueue queue,
        PhoneKeyedAccount phoneKeyed,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (await phoneKeyed.IsAsync(cancellationToken))
        {
            return PhoneKeysRefusal.Result();
        }

        if (!PassphrasePolicy.IsWellFormed(body.Passphrase))
        {
            return Results.BadRequest();
        }

        var started = await rotations.StartRotationAsync(user.UserId!.Value, user.SessionId!.Value, body.Passphrase, body.OfferToken, cancellationToken);
        return Answer(http, started, queue);
    }

    internal static async Task<IResult> RecoverAsync(
        HttpContext http,
        RecoveryRequest body,
        RequestUser user,
        IdentityLimiters limiters,
        KeyRotations rotations,
        KdfQueue queue,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId || user.SessionId is not { } sessionId || user.SignedInAt is not { } signedInAt)
        {
            return Results.Unauthorized();
        }

        if (time.GetUtcNow() - signedInAt >= RecentSignIn.Window)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!PassphrasePolicy.IsWellFormed(body.Passphrase) || !TryParse(body.RecoveryCode, out var code))
        {
            return Results.BadRequest();
        }

        using (code)
        {
            var account = IdentityLimiters.AccountKey(userId);
            if (!limiters.RecoveryFailures.HasPermit(account) || !limiters.UnlockAttempts.TryAcquire(ClientKey.For(http.Connection.RemoteIpAddress)))
            {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }

            var started = await rotations.StartRecoveryAsync(
                userId,
                sessionId,
                code,
                body.Passphrase,
                body.OfferToken,
                () => limiters.RecoveryFailures.HasPermit(account),
                () => limiters.RecoveryFailures.TryAcquire(account),
                cancellationToken);
            return Answer(http, started, queue);
        }
    }

    internal static async Task<IResult> ConfirmAsync(
        HttpContext http,
        SetupConfirm body,
        RequestUser user,
        KeyRotations rotations,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId || user.SessionId is not { } sessionId)
        {
            return Results.Unauthorized();
        }

        return await rotations.ConfirmAsync(userId, sessionId, body.LastGroup, cancellationToken) switch
        {
            KeyConfirmOutcome.Saved or KeyConfirmOutcome.SavedSessionLocked => Results.NoContent(),
            KeyConfirmOutcome.TryAgain => Results.BadRequest(),
            KeyConfirmOutcome.StartAgain => Results.StatusCode(StatusCodes.Status410Gone),
            KeyConfirmOutcome.MovedToPhone => Results.Conflict(new { reason = "MovedToPhone" }),
            _ => Results.Conflict(),
        };
    }

    private static bool TryParse(string? text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out RecoveryCode? code)
    {
        code = null;
        if (text is null || text.Length > 64)
        {
            return false;
        }

        try
        {
            code = RecoveryCode.Parse(text);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static IResult Answer(HttpContext http, (RotationOutcome Outcome, string? RecoveryCode) started, KdfQueue queue) => started.Outcome switch
    {
        RotationOutcome.Prepared => Results.Ok(new SetupStarted(started.RecoveryCode!)),
        RotationOutcome.TooWeak => Results.UnprocessableEntity(),
        RotationOutcome.WrongCode => Results.StatusCode(StatusCodes.Status403Forbidden),
        RotationOutcome.AccountLimited => Results.StatusCode(StatusCodes.Status429TooManyRequests),
        RotationOutcome.AccountBusy => QueueRefusal(http, KdfQueueStatus.AccountBusy, queue),
        RotationOutcome.TimedOut => QueueRefusal(http, KdfQueueStatus.TimedOut, queue),
        _ => Results.Conflict(),
    };

    // The account already has a job (429), or the server is busy (503).
    private static IResult QueueRefusal(HttpContext http, KdfQueueStatus status, KdfQueue queue)
    {
        if (status == KdfQueueStatus.AccountBusy)
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        http.Response.Headers.RetryAfter = ((int)queue.WaitBudget.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
}
