// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.PhoneMoves;

/// <summary>
/// <c>/account/phone-move</c>: the owner starts the move to phone keys on the web (docs/phone-keys.md). Starting needs a
/// sign-in within 10 minutes, the passphrase within 10 minutes in this unlocked session, and the typed words; the answer
/// holds the one-time code for the QR. The move can be watched and cancelled until the phone's change 2 is proposed.
/// </summary>
public static class PhoneMoveEndpoints
{
    public const string ConfirmWords = "move my keys to my phone";

    public static void MapPhoneMove(this RouteGroupBuilder account)
    {
        account.MapPost("/phone-move", StartAsync);
        account.MapGet("/phone-move", View);
        account.MapDelete("/phone-move", Cancel);
    }

    internal static async Task<IResult> StartAsync(
        PhoneMoveRequest body,
        RequestUser user,
        KeyVault vault,
        PhoneMoveStart start,
        TimeProvider time,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user is not { UserId: { } userId, SessionId: { } sessionId, SignedInAt: { } signedInAt })
        {
            return Results.Unauthorized();
        }

        if (time.GetUtcNow() - signedInAt >= PendingSetups.RecentSignIn || !vault.HasRecentPassphrase(sessionId, userId))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!string.Equals(body.Confirm, ConfirmWords, StringComparison.Ordinal))
        {
            return Results.BadRequest();
        }

        var result = await start.StartAsync(userId, sessionId, cancellationToken);
        return result switch
        {
            { Outcome: PhoneMoveOutcome.Done, Value: (PendingPhoneMove move, byte[] code) } => Results.Ok(ViewOf(move, code)),
            { Outcome: PhoneMoveOutcome.Unavailable } => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            { Outcome: PhoneMoveOutcome.NotFound } => Results.NotFound(),
            _ => Refused(result.Outcome),
        };
    }

    internal static IResult Refused(PhoneMoveOutcome outcome) =>
        Results.Json(new PhoneMoveRefused(outcome.ToString()), statusCode: StatusCodes.Status409Conflict);

    private static IResult View(RequestUser user, PendingPhoneMoves moves, HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        return moves.Find(userId) is { } move ? Results.Ok(ViewOf(move, null)) : Results.NotFound();
    }

    private static IResult Cancel(RequestUser user, PendingPhoneMoves moves, ManifestAnchors anchors)
    {
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (moves.Find(userId) is not { } move)
        {
            return Results.NotFound();
        }

        if (!anchors.CancelPhoneMove(userId, move.MoveId))
        {
            return Results.Conflict();
        }

        moves.Remove(userId, move.MoveId);
        return Results.NoContent();
    }

    private static PhoneMoveView ViewOf(PendingPhoneMove move, byte[]? code) =>
        new(move.MoveId, code, move.CodeExpiresAt, move.Until, move.HandedOffTo is null ? "started" : "handedOff");
}
