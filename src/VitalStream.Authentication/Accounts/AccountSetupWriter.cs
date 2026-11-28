// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Saves a confirmed setup in one transaction: the manifest counter is taken atomically with
/// <c>max(counter + 1, unix milliseconds)</c> (as <see cref="ManifestSigner.NextCounter"/>) by the same statement that claims the account (only while it has no identity
/// key), then the keys, wraps, consent and manifest number 1 are written. The block may run again after a dropped
/// connection, also after a commit whose reply was lost; it then finds its own identity key and reports success.
/// </summary>
public sealed class AccountSetupWriter(BoundContextFactory contexts, ManifestAnchors anchors, TimeProvider time)
{
    /// <summary>True when the setup is saved; false when the account already had keys (another setup won).</summary>
    public async Task<bool> SaveAsync(Pending<PreparedSetup> pending, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(pending.Keys.UserId);
        var strategy = outer.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () => await AttemptAsync(pending, cancellationToken));
    }

    private async Task<bool> AttemptAsync(Pending<PreparedSetup> pending, CancellationToken cancellationToken)
    {
        var setup = pending.Keys;
        var now = time.GetUtcNow();
        await using var context = contexts.For(setup.UserId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var counters = await context.Database.SqlQuery<long>(
                $"""
                UPDATE users SET manifest_counter = GREATEST(manifest_counter + 1, {now.ToUnixTimeMilliseconds()})
                WHERE id = {setup.UserId} AND identity_public_key IS NULL
                RETURNING manifest_counter AS "Value"
                """)
            .ToListAsync(cancellationToken);
        if (counters.Count == 0)
        {
            var existing = await context.Users.Select(u => u.IdentityPublicKey).SingleOrDefaultAsync(cancellationToken);
            return existing is not null && existing.AsSpan().SequenceEqual(setup.IdentityPublicKey);
        }

        var user = await context.Users.SingleAsync(cancellationToken);
        user.Name = pending.Keys.Name;
        user.ConsentVersion = pending.Keys.ConsentVersion;
        user.ConsentedAt = now;
        user.KeyEpoch = setup.KeyEpoch;
        user.IdentityPublicKey = setup.IdentityPublicKey;
        user.WrappedIdentityKey = setup.WrappedIdentityKey;
        user.ManifestCounter = counters[0];
        user.Manifest = setup.SignManifest(counters[0]);
        context.GroupKeys.AddRange(setup.GroupKeyRows());
        context.KeyWraps.AddRange(setup.KeyWrapRows());
        await context.SaveChangesAsync(cancellationToken);
        anchors.Propose(setup.UserId, user.Manifest);
        await transaction.CommitAsync(cancellationToken);
        anchors.Confirm(setup.UserId, user.Manifest);
        return true;
    }
}
