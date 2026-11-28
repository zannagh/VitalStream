// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// Pairing codes: 128 random bits, single-use, valid for <see cref="DevicePolicy.PairingCodeLifetime"/>, stored as a
/// hash and owned by the account. Only an unlocked session with a recently typed passphrase may ask for one (the
/// endpoint checks that), whether it shows the code as a QR code or is the phone itself after a passphrase unlock.
/// </summary>
public sealed class PairingCodes(BoundContextFactory contexts, TimeProvider time)
{
    /// <summary>A new code, or null when the account has no keys or already holds the most unused codes it may.</summary>
    public async Task<IssuedPairingCode?> IssueAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        var identity = await context.Users.Select(u => u.IdentityPublicKey).SingleAsync(cancellationToken);
        var live = await context.OneTimeTokens
            .CountAsync(t => t.Purpose == TokenPurpose.Pairing && t.UsedAt == null && t.ExpiresAt > now, cancellationToken);
        if (identity is null || live >= DevicePolicy.MaxLivePairingCodes)
        {
            return null;
        }

        var code = SecretTokens.New(DevicePolicy.PairingCodeBytes);
        var expiresAt = now + DevicePolicy.PairingCodeLifetime;
        context.OneTimeTokens.Add(new OneTimeToken
        {
            IdHash = SecretTokens.Hash(code),
            Purpose = TokenPurpose.Pairing,
            UserId = userId,
            ExpiresAt = expiresAt,
        });
        await context.SaveChangesAsync(cancellationToken);
        return new IssuedPairingCode(code, expiresAt, identity);
    }
}
