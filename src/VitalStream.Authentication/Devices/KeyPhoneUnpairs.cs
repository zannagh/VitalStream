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
/// phone may refuse it (behind Face ID on the phone); the request, a refusal and the unpairing each write a notice. A
/// device a recovery waits from is never unpaired from the web: the recovery is cancelled instead, under the web's limit.
/// One waits at a time, the other way round as well: a held unpairing is refused while a recovery waits, and a recovery
/// may not start while a held unpairing waits. Every check runs under the account lock, which a recovery request takes
/// too. The anchor file holds the held unpairing, so the database alone can neither shorten the wait nor make one up;
/// when the server cannot vouch for the account's phone keys, every phone counts as the one that holds them.
/// </summary>
public sealed class KeyPhoneUnpairs(BoundContextFactory contexts, DeviceUnpairing unpairing, ManifestAnchors anchors, TimeProvider time)
{
    public static readonly TimeSpan Wait = TimeSpan.FromHours(24);

    /// <summary>The owner's unpairing on the web: at once, held, or refused (see the class).</summary>
    public Task<UnpairOutcome> FromWebAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken) =>
        unpairing.UnpairAsync(
            userId, deviceId, NoticeKind.DeviceUnpaired, (context, token) => HoldOrRefuseAsync(context, userId, deviceId, token), cancellationToken);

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

            // Ended under the lock, before the commit: a carry-out waiting for the lock finds nothing left to do.
            anchors.EndPhoneUnpair(userId, held);
            context.Notices.Add(NoticeRows.New(userId, NoticeKind.PhoneUnpairRefused, time.GetUtcNow(), deviceId: deviceId));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }

    /// <summary>Carries out a held unpairing whose 24 hours are over. True when the phone was unpaired.</summary>
    public async Task<bool> CarryOutAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (anchors.PhoneUnpairOf(userId) is not { } held || held.RequestedAt + Wait > time.GetUtcNow())
        {
            return false;
        }

        // Read again under the lock: a refusal committed first leaves nothing to carry out.
        var outcome = await unpairing.UnpairAsync(
            userId,
            held.DeviceId,
            NoticeKind.PhoneUnpairDone,
            (_, _) => Task.FromResult(anchors.PhoneUnpairOf(userId) == held ? null : (UnpairOutcome?)UnpairOutcome.NotFound),
            cancellationToken);
        anchors.EndPhoneUnpair(userId, held);
        return outcome == UnpairOutcome.Unpaired;
    }

    public override string ToString() => nameof(KeyPhoneUnpairs);

    // Under the account lock. Null: unpair at once (also for a device that is gone or already unpaired, which the
    // unpairing answers as before).
    private async Task<UnpairOutcome?> HoldOrRefuseAsync(VitalStreamDbContext context, Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        if (!await context.Devices.AnyAsync(d => d.Id == deviceId && d.RevokedAt == null, cancellationToken))
        {
            return null;
        }

        var waiting = anchors.RecoveryOf(userId)?.DeviceId;
        var stored = await context.PhoneRecoveries.AsNoTracking().Select(r => (Guid?)r.DeviceId).SingleOrDefaultAsync(cancellationToken);
        if (waiting == deviceId || stored == deviceId)
        {
            return UnpairOutcome.RecoveryWaits;
        }

        if (!await HoldsTheKeysAsync(context, userId, deviceId, cancellationToken))
        {
            return null;
        }

        if (waiting is not null || stored is not null)
        {
            return UnpairOutcome.RecoveryWaits;
        }

        var now = time.GetUtcNow();
        anchors.RecordPhoneUnpair(userId, new HeldPhoneUnpair(deviceId, now));
        var held = anchors.PhoneUnpairOf(userId)!;

        // Once per held unpairing, also when the attempt that recorded it in the anchor did not commit.
        if (!await context.Notices.AnyAsync(
            n => n.Kind == NoticeKind.PhoneUnpairRequested && n.DeviceId == deviceId && n.CreatedAt >= held.RequestedAt, cancellationToken))
        {
            context.Notices.Add(NoticeRows.New(userId, NoticeKind.PhoneUnpairRequested, now, deviceId: deviceId));
        }

        return UnpairOutcome.Held;
    }

    // The phone the vouched pin names; every phone when the server cannot vouch for the account's phone keys.
    private async Task<bool> HoldsTheKeysAsync(VitalStreamDbContext context, Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        return !vouched || head?.Pin.Phone.PhoneId == deviceId;
    }
}
