// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// Pairing codes: 128 random bits, single-use, valid for <see cref="DevicePolicy.PairingCodeLifetime"/>, stored as a
/// hash and owned by the account. Only an unlocked session with a recently typed passphrase may ask for one (the
/// endpoint checks that), whether it shows the code as a QR code or is the phone itself after a passphrase unlock.
/// </summary>
public sealed class PairingCodes(BoundContextFactory contexts, ManifestAnchors anchors, TokenHashes hashes, OneTimeTokenIntegrity tokenRows, TimeProvider time)
{
    /// <summary>
    /// A new code, or null when the account has no keys, its identity key is not the anchored one, or it already holds
    /// the most unused codes it may.
    /// </summary>
    public async Task<IssuedPairingCode?> IssueAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        var identity = user.IdentityPublicKey;
        var live = await context.OneTimeTokens
            .CountAsync(t => t.Purpose == TokenPurpose.Pairing && t.UsedAt == null && t.ExpiresAt > now, cancellationToken);

        // The phone pins the identity key handed out here: it must be the anchored one, not one planted in the database.
        // An account still in setup pairs its first phone with a setup code only, never with a pairing code.
        if (identity is null || user.AccountState != AccountState.Ready || live >= DevicePolicy.MaxLivePairingCodes
            || anchors.IsLost || !anchors.VouchesFor(user))
        {
            return null;
        }

        var code = SecretTokens.New(DevicePolicy.PairingCodeBytes);
        var expiresAt = now + DevicePolicy.PairingCodeLifetime;
        var row = tokenRows.Issue(hashes.Code(code), TokenPurpose.Pairing, userId, expiresAt);
        context.OneTimeTokens.Add(row);
        await context.SaveChangesAsync(cancellationToken);
        return new IssuedPairingCode(code, row.ExpiresAt, identity);
    }
}
