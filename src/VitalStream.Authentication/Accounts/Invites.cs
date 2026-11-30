// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Invite codes: single-use, valid for 7 days, stored as a hash and owned by the account that issued them. Redeeming one
/// creates an account (see <see cref="AccountCreator"/>).
/// </summary>
public sealed class Invites(BoundContextFactory contexts, TokenHashes hashes, TimeProvider time)
{
    /// <summary>128 bits.</summary>
    public const int CodeBytes = 16;

    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>A new invite from <paramref name="issuerId"/>. The code is returned once and never stored.</summary>
    public async Task<IssuedInvite> CreateAsync(Guid issuerId, CancellationToken cancellationToken)
    {
        var code = SecretTokens.New(CodeBytes);
        var expiresAt = time.GetUtcNow() + Lifetime;
        await using var context = contexts.For(issuerId);
        context.OneTimeTokens.Add(new OneTimeToken
        {
            IdHash = hashes.Hash(code),
            Purpose = TokenPurpose.Invite,
            UserId = issuerId,
            ExpiresAt = expiresAt,
        });
        await context.SaveChangesAsync(cancellationToken);
        return new IssuedInvite(code, expiresAt);
    }
}
