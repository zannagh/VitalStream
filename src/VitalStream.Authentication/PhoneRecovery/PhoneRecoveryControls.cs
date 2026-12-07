// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// What may stop a recovery (docs/phone-keys.md, recovery): the pinned phone cancels it, and then no recovery may start for
/// seven days; the recovery device withdraws its own; the owner on the web, after a fresh passkey sign-in, cancels it or
/// removes the recovery device. The pinned phone may also give the account a new recovery code (a new recovery seal and
/// verifier) at any time, a freeze included, which kills a leaked code and every proof made with it.
/// </summary>
public sealed class PhoneRecoveryControls(BoundContextFactory contexts, ManifestAnchors anchors, DeviceGrants grants, TimeProvider time)
{
    public static readonly TimeSpan BlockAfterCancel = TimeSpan.FromDays(7);

    /// <summary>Cancels from a device (<paramref name="deviceId"/>) or, with null, from the owner's fresh web session.</summary>
    public async Task<RecoveryCancelOutcome> CancelAsync(Guid userId, Guid? deviceId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(() => CancelOnceAsync(userId, deviceId, cancellationToken));
    }

    /// <summary>Replaces the recovery seal and verifier of the current key epoch; only from the pinned phone. False otherwise.</summary>
    public async Task<bool> RotateCodeAsync(Guid userId, Guid deviceId, MoveRecovery? recovery, CancellationToken cancellationToken)
    {
        if (recovery is not { Sealed.Length: PhoneMoveSeals.SealedSize, Verifier.Length: 32 } || recovery.RecoveryId == Guid.Empty)
        {
            return false;
        }

        await using var context = contexts.For(userId);
        var pin = await PinAsync(context, cancellationToken);
        if (pin is null || pin.Phone.PhoneId != deviceId)
        {
            return false;
        }

        var updated = await context.PhoneKeySeals.Where(s => s.IsRecovery && s.KeyEpoch == pin.KeyEpoch).ExecuteUpdateAsync(
            u => u.SetProperty(s => s.RecoveryId, recovery.RecoveryId).SetProperty(s => s.Sealed, recovery.Sealed!).SetProperty(s => s.Verifier, recovery.Verifier),
            cancellationToken);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.RecoveryCodeChanged, time.GetUtcNow(), deviceId: deviceId));
        await context.SaveChangesAsync(cancellationToken);
        return updated == 1;
    }

    /// <summary>Unpairs every recovery device of the account and cancels what waits; from the owner's fresh web session.</summary>
    public async Task<int> RemoveRecoveryDevicesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        var devices = (await context.Devices.Where(d => d.RevokedAt == null).ToListAsync(cancellationToken))
            .Where(d => grants.IsRecovery(d.Id, userId)).ToList();
        foreach (var device in devices)
        {
            grants.Withdraw(device.Id, userId);
            device.RevokedAt = now;
        }

        await context.SaveChangesAsync(cancellationToken);
        if (devices.Count > 0)
        {
            await CancelAsync(userId, null, cancellationToken);
        }

        return devices.Count;
    }

    /// <summary>When the waiting recovery is due, and whether a recovery device is paired: what the Security page shows.</summary>
    public async Task<(DateTimeOffset? DueAt, bool RecoveryDevice)> StatusAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var ids = await context.Devices.Where(d => d.RevokedAt == null).Select(d => d.Id).ToListAsync(cancellationToken);
        return (anchors.RecoveryOf(userId)?.RequestedAt + PhoneRecoveries.Wait, ids.Any(id => grants.IsRecovery(id, userId)));
    }

    public override string ToString() => nameof(PhoneRecoveryControls);

    private static async Task<PhoneManifestPin?> PinAsync(VitalStreamDbContext context, CancellationToken cancellationToken) =>
        await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken) is { } encoded ? PhoneManifestPinCodec.Decode(encoded) : null;

    private async Task<RecoveryCancelOutcome> CancelOnceAsync(Guid userId, Guid? deviceId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await AccountLock.TakeAsync(context, userId, cancellationToken);
        var row = await context.PhoneRecoveries.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var waiting = anchors.RecoveryOf(userId);
        var fromPhone = deviceId is { } id && (await PinAsync(context, cancellationToken))?.Phone.PhoneId == id;
        var allowed = deviceId is null || fromPhone || (row?.DeviceId == deviceId && waiting?.DeviceId == deviceId);
        if (row is null && waiting is null)
        {
            return RecoveryCancelOutcome.NotFound;
        }

        if (!allowed)
        {
            return RecoveryCancelOutcome.Forbidden;
        }

        if (fromPhone)
        {
            anchors.BlockRecoveries(userId, now + BlockAfterCancel);
        }

        anchors.EndRecovery(userId);
        await context.PhoneRecoveries.ExecuteDeleteAsync(cancellationToken);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.RecoveryCancelled, now, deviceId: deviceId));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return RecoveryCancelOutcome.Cancelled;
    }
}
