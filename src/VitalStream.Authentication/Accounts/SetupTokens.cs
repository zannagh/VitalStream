// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// The single-use token that claims a fresh instance: whoever presents it creates the owner account. There is one setup
/// token row at most; issuing a new one replaces it.
/// </summary>
public sealed class SetupTokens(BoundContextFactory contexts, TimeProvider time)
{
    /// <summary>256 bits.</summary>
    public const int TokenBytes = 32;

    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    /// <summary>A new setup token if the instance has no owner yet, otherwise null (and any old setup token is removed).</summary>
    /// <remarks>Repeat-safe: a retried attempt replaces the row again, and only the returned token is valid.</remarks>
    public async Task<string?> IssueIfUnclaimedAsync(CancellationToken cancellationToken)
    {
        var token = SecretTokens.New(TokenBytes);
        await using var outer = contexts.For(null);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(
            cancel => IssueOnceAsync(token, cancel),
            cancellationToken);
    }

    // Reads across users (is there an owner?) and writes the one row that has no owner, so an anonymous context suffices.
    private async Task<string?> IssueOnceAsync(string token, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(null);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var setupTokens = context.OneTimeTokens.IgnoreQueryFilters().Where(t => t.Purpose == TokenPurpose.Setup);
        await setupTokens.ExecuteDeleteAsync(cancellationToken);

        var claimed = await context.Users.IgnoreQueryFilters().AnyAsync(u => u.IsOwner, cancellationToken);
        if (!claimed)
        {
            context.OneTimeTokens.Add(new OneTimeToken
            {
                IdHash = SecretTokens.Hash(token),
                Purpose = TokenPurpose.Setup,
                ExpiresAt = time.GetUtcNow() + Lifetime,
            });
            await context.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return claimed ? null : token;
    }
}
