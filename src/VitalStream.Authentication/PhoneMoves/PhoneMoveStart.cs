// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// Starts a move to phone keys, for an owner the web already checked (fresh sign-in, passphrase within 10 minutes, the
/// typed words, an unlocked session). The account must hold server-made keys the anchor vouches for, and no API keys,
/// webhooks or management keys: their re-approval on the phone comes with a later version. The anchor notes the move,
/// bound to the committed server manifest (<see cref="ManifestAnchors.RecordPhoneMove"/>).
/// </summary>
public sealed class PhoneMoveStart(
    BoundContextFactory contexts,
    ManifestAnchors anchors,
    PendingPhoneMoves moves,
    TimeProvider time)
{
    public async Task<PhoneMoveResult> StartAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        if (user.KeyAuthority != KeyAuthority.Server || user.Manifest is null || !anchors.VouchesFor(user))
        {
            return PhoneMoveResult.Of(PhoneMoveOutcome.NotServerKeys);
        }

        if (await HasClientsAsync(context, time.GetUtcNow(), cancellationToken))
        {
            return PhoneMoveResult.Of(PhoneMoveOutcome.HasClients);
        }

        var moveId = Guid.NewGuid();
        var bound = anchors.RecordPhoneMove(userId, moveId, time.GetUtcNow() + PendingPhoneMoves.MoveLifetime);
        if (bound is not { } move || !move.Hash.AsSpan().SequenceEqual(SHA256.HashData(user.Manifest)))
        {
            return PhoneMoveResult.Of(PhoneMoveOutcome.Unavailable);
        }

        var (pending, code) = moves.Start(userId, sessionId, moveId, move.Counter, move.Hash);
        return new PhoneMoveResult(PhoneMoveOutcome.Done, Value: (pending, code));
    }

    /// <summary>Whether the account has API keys, webhook keys or management keys in force, or webhooks.</summary>
    internal static async Task<bool> HasClientsAsync(
        VitalStreamDbContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        await context.ApiCredentials.AnyAsync(c => c.RevokedAt == null && c.ExpiresAt > now, cancellationToken)
        || await context.Webhooks.AnyAsync(cancellationToken);
}
