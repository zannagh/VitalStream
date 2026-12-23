// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// What may stop a recovery (docs/phone-keys.md, recovery): the pinned phone cancels it, and then no recovery may start for
/// seven days; the recovery device withdraws its own; the owner on the web, after a fresh passkey sign-in, cancels it or
/// removes the recovery device, but only once until the pinned phone acts or a recovery is carried out, so that a stolen
/// passkey cannot hold a recovery back for good. Every web cancel is announced. A new recovery code comes only with a new
/// kit (<see cref="PhoneKitRenewals"/>), under its rules.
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

    /// <summary>
    /// Unpairs every recovery device of the account and cancels what waits; from the owner's fresh web session. With a
    /// recovery waiting, this is the web's one cancel: once used, null (refused) until the pinned phone acts.
    /// </summary>
    public async Task<int?> RemoveRecoveryDevicesAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (anchors.RecoveryOf(userId) is not null && anchors.WebCancelUsed(userId))
        {
            return null;
        }

        var removed = new HashSet<Guid>();
        await using var outer = contexts.For(userId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(() => RemoveOnceAsync(userId, removed, cancellationToken));
        foreach (var deviceId in removed)
        {
            anchors.EndPhoneUnpairOf(userId, deviceId);
        }

        if (removed.Count > 0)
        {
            await CancelAsync(userId, null, cancellationToken);
        }

        return removed.Count;
    }

    /// <summary>When the waiting recovery is due, and whether a recovery device is paired: what the Security page shows.</summary>
    public (DateTimeOffset? DueAt, bool RecoveryDevice) Status(Guid userId) =>
        (anchors.RecoveryOf(userId)?.RequestedAt + PhoneRecoveries.Wait, RecoveryDevicesOf(userId, anchors.PhoneHeadOf(userId)?.PhoneId).Count > 0);

    public override string ToString() => nameof(PhoneRecoveryControls);

    // From the grant file, not the rows: one that a database writer marked unpaired still has its rights there.
    private List<Guid> RecoveryDevicesOf(Guid userId, Guid? phone) =>
        [.. grants.RecoveryDevices().Where(d => d.UserId == userId && d.DeviceId != phone).Select(d => d.DeviceId)];

    // Under the account's lock: the account's phone, as the anchor holds it, never as an unvouched pin in the database says,
    // which could otherwise hide a recovery device from the owner. Ends what an earlier takeover left proposed.
    private async Task<Guid?> PhoneAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken) =>
        (await PhoneProposals.EndAsync(context, anchors, userId, cancellationToken))?.Pin.Phone.PhoneId ?? anchors.PhoneHeadOf(userId)?.PhoneId;

    // Under the account's lock, so no takeover is under way: a device that has become the account's phone is not removed, also
    // while the grant file still calls it a recovery device. Those withdrawn stay in the set for another attempt.
    private async Task RemoveOnceAsync(Guid userId, HashSet<Guid> removed, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await AccountLock.TakeAsync(context, userId, cancellationToken);

        // The grants go before the commit: a caller that goes away now must not leave a device paired without one.
        cancellationToken = CancellationToken.None;
        var pinned = await PhoneAsync(context, userId, cancellationToken);
        foreach (var deviceId in RecoveryDevicesOf(userId, pinned))
        {
            removed.Add(deviceId);
            grants.Withdraw(deviceId, userId);
        }

        await context.Devices.Where(d => removed.Contains(d.Id) && d.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<RecoveryCancelOutcome> CancelOnceAsync(Guid userId, Guid? deviceId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await AccountLock.TakeAsync(context, userId, cancellationToken);
        var row = await context.PhoneRecoveries.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var waiting = anchors.RecoveryOf(userId);
        var pinned = await PhoneAsync(context, userId, cancellationToken);
        var fromPhone = deviceId is { } id && pinned == id;
        var allowed = deviceId is null || fromPhone || (row?.DeviceId == deviceId && waiting?.DeviceId == deviceId);

        // Carried out already, with only the anchor's record left (the worker ends it): nothing waits to be cancelled.
        if (row is null && (waiting is null || waiting.DeviceId == pinned))
        {
            return RecoveryCancelOutcome.NotFound;
        }

        if (!allowed)
        {
            return RecoveryCancelOutcome.Forbidden;
        }

        if (deviceId is null && anchors.WebCancelUsed(userId))
        {
            return RecoveryCancelOutcome.Forbidden;
        }

        if (fromPhone)
        {
            anchors.BlockRecoveries(userId, now + BlockAfterCancel);
            anchors.RestoreWebCancel(userId);
        }
        else if (deviceId is null)
        {
            anchors.UseWebCancel(userId);
        }

        anchors.EndRecovery(userId);
        await context.PhoneRecoveries.ExecuteDeleteAsync(cancellationToken);
        var notice = deviceId is null ? NoticeKind.RecoveryCancelledOnWeb : NoticeKind.RecoveryCancelled;
        context.Notices.Add(NoticeRows.New(userId, notice, now, deviceId: deviceId));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return anchors.HoldsOpenTakeover(userId) && RecoveryDevicesOf(userId, pinned).Count > 0
            ? RecoveryCancelOutcome.CancelledTakeoverOpen
            : RecoveryCancelOutcome.Cancelled;
    }
}
