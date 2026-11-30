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
public sealed class SetupTokens(BoundContextFactory contexts, TokenHashes hashes, TimeProvider time)
{
    /// <summary>256 bits.</summary>
    public const int TokenBytes = 32;

    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    // Serializes issuing across connections, so two issuers can never both believe their token is the valid one.
    private const string IssueLock = "SELECT pg_advisory_xact_lock(hashtextextended('vitalstream.setup-token', 0))";

    /// <summary>
    /// Issues a token if the instance has no owner: always when <paramref name="replaceLive"/> is set (at start, when the
    /// old token is no longer known), otherwise only when no unused, unexpired one exists. A claimed instance loses any
    /// setup token row.
    /// </summary>
    /// <remarks>Repeat-safe: a retried attempt replaces the row again, and only the returned token is valid.</remarks>
    public async Task<SetupTokenOutcome> IssueIfUnclaimedAsync(bool replaceLive, CancellationToken cancellationToken)
    {
        var token = SecretTokens.New(TokenBytes);
        await using var outer = contexts.For(null);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(
            cancel => IssueOnceAsync(token, replaceLive, cancel),
            cancellationToken);
    }

    // Reads across users (is there an owner?) and writes the one row that has no owner, so an anonymous context suffices.
    private async Task<SetupTokenOutcome> IssueOnceAsync(string token, bool replaceLive, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(null);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(IssueLock, cancellationToken);
        var setupTokens = context.OneTimeTokens.IgnoreQueryFilters().Where(t => t.Purpose == TokenPurpose.Setup);
        var now = time.GetUtcNow();

        var claimed = await context.Users.IgnoreQueryFilters().AnyAsync(u => u.IsOwner, cancellationToken);
        if (!claimed && !replaceLive && await setupTokens.AnyAsync(t => t.UsedAt == null && t.ExpiresAt > now, cancellationToken))
        {
            return new SetupTokenOutcome(Claimed: false, Token: null);
        }

        await setupTokens.ExecuteDeleteAsync(cancellationToken);
        if (!claimed)
        {
            context.OneTimeTokens.Add(new OneTimeToken
            {
                IdHash = hashes.Hash(token),
                Purpose = TokenPurpose.Setup,
                ExpiresAt = now + Lifetime,
            });
            await context.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new SetupTokenOutcome(claimed, claimed ? null : token);
    }
}
