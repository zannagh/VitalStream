// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// Unpairs a device: its credential stops working at once (the row stays, since samples name the device that uploaded
/// them) and a notice tells the web UI and the remaining devices. While a reset or account deletion is pending, the last
/// enrolled device is never unpaired, whoever asks, so one device that can cancel it always remains; a device whose
/// credential expired does not count, since it can no longer cancel anything. The account row is
/// locked for the check, and a reset request takes the same lock, so the check cannot race a request or a second unpair.
/// The device's entry in <see cref="DeviceGrants"/> is held back first (<see cref="DeviceGrants.SuspendForUnpair"/>: no
/// writes, and the phone may sign in only to cancel the reset) and removed when the unpairing proceeds; when it is refused
/// because the device is the last canceller, it stays held back until the reset ends, which withdraws it. A caller may
/// pass a guard, run under the account lock before anything else: an outcome from it is the answer, and whatever it added
/// to the context is committed; null lets the unpairing go ahead.
/// </summary>
public sealed class DeviceUnpairing(BoundContextFactory contexts, DeviceGrants grants, ManifestAnchors anchors, TimeProvider time)
{
    public Task<UnpairOutcome> UnpairAsync(Guid userId, Guid deviceId, NoticeKind notice, CancellationToken cancellationToken) =>
        UnpairAsync(userId, deviceId, notice, guard: null, pendingFromAnchor: false, cancellationToken);

    public async Task<UnpairOutcome> UnpairAsync(
        Guid userId,
        Guid deviceId,
        NoticeKind notice,
        Func<VitalStreamDbContext, CancellationToken, Task<UnpairOutcome?>>? guard,
        bool pendingFromAnchor,
        CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var pending = await context.Database.SqlQuery<bool>(
                    $"""
                    SELECT (reset_due_at IS NOT NULL) AS "Value"
                    FROM users WHERE id = {userId} FOR UPDATE
                    """)
                .ToListAsync(cancellationToken);

            // A pending deletion is the anchor's to say (read under the row lock, which a deletion request takes too).
            if (pending.Count == 1 && anchors.HasDeleteRequest(userId))
            {
                pending[0] = true;
            }

            // A held unpairing that falls due goes by the anchor alone: a reset date written into the database must not
            // defer it for ever (and with it every recovery, which never waits beside it).
            if (pending.Count == 1 && pendingFromAnchor)
            {
                pending[0] = anchors.HasCancellableState(userId);
            }

            if (pending.Count == 1 && guard is not null && await guard(context, cancellationToken) is { } guarded)
            {
                await context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return guarded;
            }

            var device = await context.Devices.AsNoTracking()
                .Where(d => d.Id == deviceId)
                .Select(d => new { d.RevokedAt })
                .SingleOrDefaultAsync(cancellationToken);

            // Outside Postgres and before anything else, whatever the row says or whether the unpairing goes ahead: the
            // grant is held back at once, so the phone gets no more writes. A phone
            // kept only as the last canceller of a pending reset may still sign in, for cancelling it and nothing else.
            grants.SuspendForUnpair(deviceId, userId);
            var now = time.GetUtcNow();
            if (device is { RevokedAt: null } && pending.Count == 1 && pending[0] && !await AnotherCancellerAsync(context, deviceId, now, cancellationToken))
            {
                return UnpairOutcome.LastCanceller;
            }

            // A row hidden or edited in the database must not keep its grant either.
            grants.Withdraw(deviceId, userId);

            if (device is null || pending.Count == 0)
            {
                return UnpairOutcome.NotFound;
            }

            if (device.RevokedAt is not null)
            {
                return UnpairOutcome.AlreadyUnpaired;
            }

            await context.Devices.Where(d => d.Id == deviceId).ExecuteUpdateAsync(
                u => u.SetProperty(d => d.RevokedAt, now).SetProperty(d => d.PendingTokenHash, (byte[]?)null),
                cancellationToken);
            context.Notices.Add(NoticeRows.New(userId, notice, now, deviceId: deviceId));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            // However it was unpaired (by itself too), a held unpairing of this device has nothing left to wait for.
            anchors.EndPhoneUnpairOf(userId, deviceId);
            return UnpairOutcome.Unpaired;
        });
    }

    // Another phone that can still cancel the reset: paired, not expired, and named by the device grant file (so able to
    // sign in at all). A live row without a usable grant counts for nothing.
    private async Task<bool> AnotherCancellerAsync(VitalStreamDbContext context, Guid deviceId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var others = await context.Devices.AsNoTracking()
            .Where(d => d.Id != deviceId && d.RevokedAt == null && d.ExpiresAt > now)
            .ToListAsync(cancellationToken);
        return others.Any(d => grants.Names(d.Id, d.UserId, d.PublicKey));
    }
}
