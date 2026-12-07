// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// The recovery seal for the key epoch of the newest manifest the anchor vouches for (docs/phone-keys.md, recovery).
/// Null while the server holds the keys, when the anchor vouches for nothing, or when no seal of that epoch is stored.
/// </summary>
public sealed class RecoverySeals(BoundContextFactory contexts, ManifestAnchors anchors)
{
    public async Task<RecoverySealView?> ReadAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        if (!await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return null;
        }

        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        if (!vouched || head is null)
        {
            return null;
        }

        var seal = await context.PhoneKeySeals.AsNoTracking()
            .SingleOrDefaultAsync(s => s.IsRecovery && s.KeyEpoch == head.Pin.KeyEpoch && s.RecoveryId != null, cancellationToken);
        return seal is null || !seal.PublicKey.AsSpan().SequenceEqual(head.Pin.IdentityPublicKey)
            ? null
            : new RecoverySealView(seal.RecoveryId!.Value, seal.KeyEpoch, seal.PublicKey, seal.Sealed);
    }
}
