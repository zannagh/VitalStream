// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// Completes unpairings that were held back only because the phone was the last canceller of a pending reset or account
/// deletion. Every path that ends or clears one calls it: cancelling, carrying it out, and a key rotation or recovery. The database
/// part comes first (<see cref="MarkAsync"/>, inside the caller's transaction: the phone is marked unpaired, with a
/// notice); the grants are withdrawn only after that commit (<see cref="Finish"/>). A failed or repeated attempt
/// therefore finds the grants still held back and simply does it again, and a phone already marked gets no second
/// notice. Whatever a path did or failed to do, one rule settles the rest: a held-back unpairing is valid only while the
/// manifest anchor shows an open reset or deletion request for the account (<see cref="ManifestAnchors.HoldsCanceller"/>;
/// the device authenticator refuses it otherwise), and <see cref="SettleAsync"/>, run by the reset worker each tick and by
/// the device grant sweep at start and each tick, completes every one whose account has neither in the anchor.
/// </summary>
public sealed class HeldUnpairings(DeviceGrants grants, ManifestAnchors anchors)
{
    /// <summary>Marks the account's held-back phones unpaired. Returns them, for <see cref="Finish"/> after the commit.</summary>
    public async Task<IReadOnlyList<Guid>> MarkAsync(VitalStreamDbContext context, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var held = grants.UnpairPendingOf(userId);
        if (held.Count == 0)
        {
            return held;
        }

        // A notice only for the rows this update changed: one marked meanwhile by someone else gets none from here.
        var ids = held.ToArray();
        var changed = await context.Database.SqlQuery<Guid>(
                $"""
                UPDATE devices SET revoked_at = {now}, pending_token_hash = NULL
                WHERE id = ANY({ids}) AND user_id = {userId} AND revoked_at IS NULL
                RETURNING id AS "Value"
                """)
            .ToListAsync(cancellationToken);
        if (changed.Count > 0)
        {
            context.Notices.AddRange(changed.Select(id => NoticeRows.New(userId, NoticeKind.DeviceUnpaired, now, deviceId: id)));
            await context.SaveChangesAsync(cancellationToken);
        }

        return held;
    }

    /// <summary>Withdraws the grants of <paramref name="held"/> (those still held back). Call after the commit.</summary>
    public void Finish(Guid userId, IReadOnlyList<Guid> held) => grants.WithdrawUnpairPending(userId, held);

    /// <summary>
    /// For a repeat that found its earlier attempt already committed (a lost commit reply): withdraws the held-back grants
    /// whose rows that attempt marked unpaired. Rows still live keep theirs, so none ends up live without a grant.
    /// </summary>
    public async Task FinishMarkedAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var held = grants.UnpairPendingOf(userId);
        if (held.Count == 0)
        {
            return;
        }

        var marked = await context.Devices.Where(d => held.Contains(d.Id) && d.RevokedAt != null).Select(d => d.Id).ToListAsync(cancellationToken);
        Finish(userId, marked);
    }

    /// <summary>
    /// Completes every held-back unpairing whose account has no reset or deletion in the manifest anchor. Repeat-safe.
    /// Does nothing before the start's anchor file check has run or while the anchor is lost: an empty file then proves
    /// no request ended.
    /// </summary>
    public async Task SettleAsync(BoundContextFactory contexts, DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var userId in grants.AccountsWithUnpairPending())
        {
            if (!anchors.StartCheck.IsCompleted || anchors.IsLost)
            {
                return;
            }

            if (!anchors.HasCancellableState(userId))
            {
                await CompleteAsync(contexts, userId, now, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Both steps in a transaction of its own, repeated on transient errors. The account row is locked first (the lock a
    /// reset or deletion request and an unpairing take), and the anchor and the grants are read again under it: a request
    /// made, or a phone held back for it, in the meantime is left alone.
    /// </summary>
    public async Task CompleteAsync(BoundContextFactory contexts, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        if (grants.UnpairPendingOf(userId).Count == 0)
        {
            return;
        }

        await using var outer = contexts.For(userId);
        var held = await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM users WHERE id = {userId} FOR UPDATE").ToListAsync(cancellationToken);
            if (anchors.HasCancellableState(userId))
            {
                return (IReadOnlyList<Guid>)[];
            }

            var marked = await MarkAsync(context, userId, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return marked;
        });
        Finish(userId, held);
    }
}
