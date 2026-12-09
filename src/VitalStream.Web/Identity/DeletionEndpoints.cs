// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Web.Identity;

/// <summary>
/// Deleting the account, after a grace of seven days. Asking needs the word "delete" and either the passphrase typed
/// within 10 minutes or, for an owner who lost both passphrase and recovery code, a passkey sign-in within 10 minutes.
/// Cancelling needs an unlocked session (or an enrolled phone, on the sync API), never one that only signed in, so
/// someone holding only a passkey cannot keep the owner's deletion from happening; an account without keys, which
/// cannot be unlocked, cancels with a fresh sign-in. Every step leaves a notice.
/// </summary>
public static class DeletionEndpoints
{
    public const string ConfirmWord = "delete";

    public static void MapDeletion(this RouteGroupBuilder account)
    {
        account.MapGet("/deletion", View);
        account.MapPost("/deletion", RequestAsync);
        account.MapDelete("/deletion", CancelAsync);
    }

    internal static async Task<IResult> RequestAsync(
        DeletionRequest body,
        RequestUser user,
        AccountDeletion deletion,
        KeyVault vault,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId || user.SessionId is not { } sessionId || user.SignedInAt is not { } signedInAt)
        {
            return Results.Unauthorized();
        }

        if (!vault.HasRecentPassphrase(sessionId, userId) && time.GetUtcNow() - signedInAt >= PendingSetups.RecentSignIn)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!string.Equals(body.Confirm, ConfirmWord, StringComparison.Ordinal))
        {
            return Results.BadRequest();
        }

        var dueAt = await deletion.RequestAsync(userId, NoticeKind.DeletionRequested, cancellationToken);
        return Results.Accepted(value: new DeletionView(dueAt));
    }

    internal static async Task<IResult> CancelAsync(
        RequestUser user,
        AccountDeletion deletion,
        KeyVault vault,
        PhoneKeyedAccount phoneKeyed,
        ManifestAnchors anchors,
        BoundContextFactory contexts,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId || user.SessionId is not { } sessionId || user.SignedInAt is not { } signedInAt)
        {
            return Results.Unauthorized();
        }

        if (!await StatusStepUp.AllowsAsync(user, vault, phoneKeyed, time)
            && !(await HasNoKeysAsync(anchors, contexts, userId, cancellationToken) && time.GetUtcNow() - signedInAt < PendingSetups.RecentSignIn))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await deletion.CancelAsync(userId, cancellationToken) ? Results.NoContent() : Results.NotFound();
    }

    // The anchor decides: an account whose anchor holds a manifest has keys, whatever the database row says. Only when the
    // anchor holds none (an account never set up, or one from before the anchor) does the row get a say, and only to
    // make the answer stricter.
    private static async Task<bool> HasNoKeysAsync(ManifestAnchors anchors, BoundContextFactory contexts, Guid userId, CancellationToken cancellationToken)
    {
        if (anchors.HasAnchoredKeys(userId))
        {
            return false;
        }

        await using var context = contexts.For(userId);
        return await context.Users.Select(u => u.IdentityPublicKey == null).SingleAsync(cancellationToken);
    }

    private static IResult View(RequestUser user, AccountDeletion deletion) =>
        user.UserId is { } userId ? Results.Ok(new DeletionView(deletion.Due(userId))) : Results.Unauthorized();
}
