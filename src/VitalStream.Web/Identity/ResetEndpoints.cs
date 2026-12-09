// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Identity;

/// <summary>
/// The delayed reset for a lost passphrase and recovery code. Asking needs no passphrase, only a passkey sign-in within
/// 10 minutes and the word "erase"; the reset is carried out 72 hours later. Cancelling needs an unlocked session (and,
/// with pairing, an enrolled device), never just a signed-in one: someone who only holds a passkey must not be able to
/// stop the owner's reset, nor the owner's cancel be undone by them. Every step leaves a notice.
/// </summary>
public static class ResetEndpoints
{
    public const string ConfirmWord = "erase";

    public static void MapReset(this RouteGroupBuilder account)
    {
        account.MapGet("/reset", ViewAsync);
        account.MapPost("/reset", RequestAsync);
        account.MapDelete("/reset", CancelAsync);
    }

    internal static async Task<IResult> CancelAsync(
        RequestUser user, AccountReset reset, KeyVault vault, PhoneKeyedAccount phoneKeyed, TimeProvider time, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId || user.SessionId is null)
        {
            return Results.Unauthorized();
        }

        if (!await StatusStepUp.AllowsAsync(user, vault, phoneKeyed, time))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await reset.CancelAsync(userId, cancellationToken) ? Results.NoContent() : Results.NotFound();
    }

    internal static async Task<IResult> RequestAsync(
        ResetRequest body,
        RequestUser user,
        AccountReset reset,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId || user.SignedInAt is not { } signedInAt)
        {
            return Results.Unauthorized();
        }

        if (time.GetUtcNow() - signedInAt >= PendingSetups.RecentSignIn)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!string.Equals(body.Confirm, ConfirmWord, StringComparison.Ordinal))
        {
            return Results.BadRequest();
        }

        return await reset.RequestAsync(userId, cancellationToken) is { } dueAt
            ? Results.Accepted(value: new ResetView(dueAt))
            : Results.Conflict();
    }

    private static async Task<IResult> ViewAsync(RequestUser user, AccountReset reset, CancellationToken cancellationToken) =>
        user.UserId is { } userId ? Results.Ok(new ResetView(await reset.DueAsync(userId, cancellationToken))) : Results.Unauthorized();
}
