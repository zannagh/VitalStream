// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Identity;

/// <summary>
/// What a setup start must pass before any Argon2id work: a passkey sign-in within <see cref="PendingSetups.RecentSignIn"/>
/// (403), no setup in progress in another live session of the account (a setup of a session that has ended is dropped)
/// and no keys yet (409), and the account's start budget (429).
/// </summary>
public sealed class SetupStartChecks(
    IDbContextFactory<VitalStreamDbContext> contexts,
    PendingSetups pending,
    IdentityLimiters limiters,
    TimeProvider time)
{
    /// <summary>The refusal, or null when the start may go ahead (the budget is then charged).</summary>
    public async Task<IResult?> RefuseAsync(RequestUser user, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId || user.SessionId is not { } sessionId || user.SignedInAt is not { } signedInAt)
        {
            return Results.Unauthorized();
        }

        if (time.GetUtcNow() - signedInAt >= PendingSetups.RecentSignIn)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (pending.OtherHolder(userId, sessionId) is { } holder)
        {
            if (await IsLiveAsync(context, holder, cancellationToken))
            {
                return Results.Conflict();
            }

            pending.DropSession(holder);
        }

        if (await context.Users.AnyAsync(u => u.IdentityPublicKey != null, cancellationToken))
        {
            return Results.Conflict();
        }

        return limiters.SetupStarts.TryAcquire(IdentityLimiters.AccountKey(userId))
            ? null
            : Results.StatusCode(StatusCodes.Status429TooManyRequests);
    }

    // The context is bound to the account, so only its own sessions are visible.
    private async Task<bool> IsLiveAsync(VitalStreamDbContext context, Guid sessionId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var idleSince = now - SessionPolicy.IdleTimeout;
        return await context.Sessions.AnyAsync(
            s => s.Id == sessionId && s.ExpiresAt > now && s.LastSeenAt > idleSince,
            cancellationToken);
    }
}
