// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// Unpairing from the web (docs/phone-keys.md, unpairing from the web). Any phone but the one that holds the keys is
/// unpaired at once. The phone that holds the keys is held: its unpairing takes effect after 24 hours, and until then that
/// phone may refuse it (behind Face ID or the passcode on the phone); the request, a refusal and the unpairing each write a notice. A
/// device a recovery waits from is never unpaired from the web: the recovery is cancelled instead, under the web's limit.
/// One waits at a time, the other way round as well: a held unpairing is refused while a recovery waits (or another held
/// unpairing), and a recovery may not start while a held unpairing waits; one that falls due while a reset or deletion
/// waits is carried out after it. Every check runs under the account lock, which a recovery request takes
/// too. The anchor file holds the held unpairing, so the database alone can neither shorten the wait nor make one up;
/// when the server cannot vouch for the account's phone keys, every phone counts as the one that holds them.
/// </summary>
public sealed class KeyPhoneUnpairs(BoundContextFactory contexts, DeviceUnpairing unpairing, ManifestAnchors anchors, TimeProvider time)
{
    public static readonly TimeSpan Wait = TimeSpan.FromHours(24);

    /// <summary>The owner's unpairing on the web: at once, held, or refused (see the class).</summary>
    public Task<UnpairOutcome> FromWebAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken) =>
        unpairing.UnpairAsync(
            userId, deviceId, NoticeKind.DeviceUnpaired, (context, token) => HoldOrRefuseAsync(context, userId, deviceId, token), pendingFromAnchor: false, cancellationToken);

    /// <summary>When the held unpairing of <paramref name="deviceId"/> (any device, with null) takes effect; null when none waits.</summary>
    public DateTimeOffset? DueAt(Guid userId, Guid? deviceId = null) =>
        anchors.PhoneUnpairOf(userId) is { } held && (deviceId is null || held.DeviceId == deviceId) ? held.RequestedAt + Wait : null;

    /// <summary>The held phone refuses its unpairing. False when none waits for this device.</summary>
    public async Task<bool> RefuseAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            if (anchors.PhoneUnpairOf(userId) is not { } held || held.DeviceId != deviceId)
            {
                return false;
            }

            // Ended under the lock, before the commit: a carry-out waiting for the lock finds nothing left to do. A refusal
            // whose commit fails puts the hold back, so a hold ends by refusal only with its notice.
            anchors.EndPhoneUnpair(userId, held);
            context.Notices.Add(NoticeRows.New(userId, NoticeKind.PhoneUnpairRefused, time.GetUtcNow(), deviceId: deviceId));
            try
            {
                await context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                await transaction.DisposeAsync();
                await RestoreAsync(userId, held);
                throw;
            }

            return true;
        });
    }

    /// <summary>
    /// The worker's pass over a held unpairing: before its 24 hours are over, writes the request's notice if the request
    /// recorded the hold but did not commit; after them, carries it out. True when the phone was unpaired.
    /// </summary>
    public async Task<bool> CarryOutAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (anchors.PhoneUnpairOf(userId) is not { } held)
        {
            return false;
        }

        if (held.RequestedAt + Wait > time.GetUtcNow())
        {
            await NoticeRequestedAsync(userId, held, cancellationToken);
            return false;
        }

        var outcome = await unpairing.UnpairAsync(
            userId, held.DeviceId, NoticeKind.PhoneUnpairDone, (_, _) => DueGuardAsync(userId, held), pendingFromAnchor: true, cancellationToken);

        // Anything else (a reset or deletion waits) keeps the hold for the next pass.
        if (outcome is UnpairOutcome.Unpaired or UnpairOutcome.AlreadyUnpaired or UnpairOutcome.NotFound)
        {
            anchors.EndPhoneUnpair(userId, held);
        }

        return outcome == UnpairOutcome.Unpaired;
    }

    public override string ToString() => nameof(KeyPhoneUnpairs);

    // Under the account lock. Null: unpair at once (also a device that is gone or already unpaired and holds no keys,
    // which the unpairing answers as before). The phone that holds the keys, or with nothing vouched any phone, loses
    // nothing at once from the web, whatever its row says, so a row hidden or edited in the database cannot withdraw its grant.
    private async Task<UnpairOutcome?> HoldOrRefuseAsync(VitalStreamDbContext context, Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        var row = await context.Devices.AsNoTracking().Where(d => d.Id == deviceId).Select(d => new { d.RevokedAt }).SingleOrDefaultAsync(cancellationToken);
        var waiting = anchors.RecoveryOf(userId)?.DeviceId;
        var stored = await context.PhoneRecoveries.AsNoTracking().Select(r => (Guid?)r.DeviceId).SingleOrDefaultAsync(cancellationToken);
        if (!await HoldsTheKeysAsync(context, userId, deviceId, cancellationToken))
        {
            return row is { RevokedAt: null } && (waiting == deviceId || stored == deviceId) ? UnpairOutcome.RecoveryWaits : null;
        }

        if (row is not { RevokedAt: null })
        {
            return row is null ? UnpairOutcome.NotFound : UnpairOutcome.AlreadyUnpaired;
        }

        if (waiting is not null || stored is not null)
        {
            return UnpairOutcome.RecoveryWaits;
        }

        if (anchors.PhoneUnpairOf(userId) is { } other && other.DeviceId != deviceId)
        {
            return UnpairOutcome.UnpairWaits;
        }

        anchors.RecordPhoneUnpair(userId, new HeldPhoneUnpair(deviceId, time.GetUtcNow()));
        await AddRequestNoticeAsync(context, userId, anchors.PhoneUnpairOf(userId)!, cancellationToken);
        return UnpairOutcome.Held;
    }

    // Under the account lock. A refusal committed first leaves nothing to carry out. While a reset or deletion waits (as the
    // anchor holds it, so a due time written into the database cannot defer it), a due hold waits too: the phone may be the
    // one left to cancel it, and must never be held back without being unpaired.
    private Task<UnpairOutcome?> DueGuardAsync(Guid userId, HeldPhoneUnpair held) =>
        Task.FromResult<UnpairOutcome?>(
            anchors.PhoneUnpairOf(userId) != held ? UnpairOutcome.NotFound
            : anchors.HasCancellableState(userId) ? UnpairOutcome.LastCanceller
            : null);

    // After a refusal whose commit failed or may not have happened: the hold goes back under the account lock, unless its
    // refusal committed after all or a recovery started meanwhile (the two never wait together). If the database cannot be
    // reached for this either, the hold stays ended: the phone stays paired, which is the side its refusal asked for.
    private async Task RestoreAsync(Guid userId, HeldPhoneUnpair held)
    {
        await using var outer = contexts.For(userId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync();
            await AccountLock.TakeAsync(context, userId, CancellationToken.None);
            var since = Microseconds(held.RequestedAt);
            var refused = await context.Notices.AnyAsync(
                n => n.Kind == NoticeKind.PhoneUnpairRefused && n.DeviceId == held.DeviceId && n.CreatedAt >= since);
            var paired = await context.Devices.AnyAsync(d => d.Id == held.DeviceId && d.RevokedAt == null);
            if (paired && !refused && anchors.RecoveryOf(userId) is null && !await context.PhoneRecoveries.AnyAsync())
            {
                anchors.RecordPhoneUnpair(userId, held);
            }

            await transaction.CommitAsync();
        });
    }

    private async Task NoticeRequestedAsync(Guid userId, HeldPhoneUnpair held, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            if (anchors.PhoneUnpairOf(userId) == held)
            {
                await AddRequestNoticeAsync(context, userId, held, cancellationToken);
                await context.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        });
    }

    // The database keeps microseconds, the anchor ticks.
    private static DateTimeOffset Microseconds(DateTimeOffset at) => at.AddTicks(-(at.UtcTicks % TimeSpan.TicksPerMicrosecond));

    // Once per held unpairing, also when the attempt that recorded it in the anchor did not commit.
    private async Task AddRequestNoticeAsync(VitalStreamDbContext context, Guid userId, HeldPhoneUnpair held, CancellationToken cancellationToken)
    {
        var since = Microseconds(held.RequestedAt);
        if (!await context.Notices.AnyAsync(
            n => n.Kind == NoticeKind.PhoneUnpairRequested && n.DeviceId == held.DeviceId && n.CreatedAt >= since, cancellationToken))
        {
            context.Notices.Add(NoticeRows.New(userId, NoticeKind.PhoneUnpairRequested, time.GetUtcNow(), deviceId: held.DeviceId));
        }
    }

    // The phone the vouched pin names; any device, its row there or not, when the server cannot vouch for the account's
    // phone keys. A database without manifest or pin is not vouched for while the anchor still holds a phone chain.
    private async Task<bool> HoldsTheKeysAsync(VitalStreamDbContext context, Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        return !vouched || (head is null ? anchors.HoldsPhoneChain(userId) : head.Pin.Phone.PhoneId == deviceId);
    }
}
