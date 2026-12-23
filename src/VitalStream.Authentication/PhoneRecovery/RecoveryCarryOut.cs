// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// Carries out a recovery whose 24 hours are over, as the anchor counts them (<see cref="PhoneRecoveries"/>). The intake
/// takes the change 4 under the account's lock; in its transaction the request is read again and must still be the one
/// the anchor recorded (whole request and device), its proof must still match the current verifier (a code the phone
/// rotated kills it), the recovery device must still be paired (one unpaired meanwhile recovers nothing, and no other
/// phone is unpaired for it), and only then are the new seals stored, the recovery device made the phone and every other
/// phone unpaired; the device grant file follows the commit (<see cref="TakeoverSettlement"/>). One carried out before
/// whose end was interrupted is only finished. A cancel committed first wins: the request is gone, so nothing is taken. What
/// no longer fits is dropped with a notice; the anchor forgets the recovery either way.
/// </summary>
public sealed class RecoveryCarryOut(
    BoundContextFactory contexts, ManifestAnchors anchors, TakeoverSettlement settlement, PhoneManifestIntake intake, TimeProvider time)
{
    /// <summary>True when the recovery was carried out.</summary>
    public async Task<bool> RunAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (anchors.RecoveryOf(userId) is not { } due || due.RequestedAt + PhoneRecoveries.Wait > now)
        {
            return false;
        }

        // A recovery device is never the pinned phone before its recovery is carried out: this one was, and then interrupted.
        var done = await settlement.SettleAsync(userId, due.DeviceId, cancellationToken) is not null
            || await TakeAsync(userId, due, now, cancellationToken);
        if (done)
        {
            anchors.RestoreWebCancel(userId);
            OnlyPhone.EndHeldUnpair(anchors, userId, due.DeviceId);
        }

        await EndAsync(userId, done ? null : NoticeKind.RecoveryStale, now, CancellationToken.None);
        return done;
    }

    public override string ToString() => nameof(RecoveryCarryOut);

    private async Task<bool> TakeAsync(Guid userId, PhoneRecoveryAnchor due, DateTimeOffset now, CancellationToken cancellationToken)
    {
        byte[]? manifest;
        await using (var context = contexts.For(userId))
        {
            var row = await context.PhoneRecoveries.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
            manifest = row is null ? null : Read(row, due)?.Manifest;
        }

        var result = manifest is null
            ? null
            : await intake.AcceptRecoveryAsync(
                userId, manifest, (context, pin) => StoreAsync(context, userId, due, manifest, pin, now, CancellationToken.None), cancellationToken);
        if (result?.Outcome != PhoneIntakeOutcome.Accepted)
        {
            return false;
        }

        // Committed, so carried out. If the grant file cannot be written, the exception goes on and the recovery stays due: the
        // next pass (or a request of one of the phones) only finishes it.
        await settlement.SettleAsync(userId, due.DeviceId, CancellationToken.None);
        return true;
    }

    // The stored request, if it is the one the anchor recorded from that device; null otherwise.
    private static RecoveryRequest? Read(PhoneRecoveryRow row, PhoneRecoveryAnchor due) =>
        row.DeviceId == due.DeviceId && Convert.ToHexStringLower(SHA256.HashData(row.Request)) == due.RequestHash
            ? JsonSerializer.Deserialize<RecoveryRequest>(row.Request)
            : null;

    // Under the account's lock, in the intake's transaction: false leaves everything as it was.
    private async Task<bool> StoreAsync(
        VitalStreamDbContext context, Guid userId, PhoneRecoveryAnchor due, byte[] manifest, PhoneManifestPin pin, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var row = await context.PhoneRecoveries.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var request = row is null || anchors.RecoveryOf(userId) != due ? null : Read(row, due);
        if (request?.Manifest is null || !request.Manifest.AsSpan().SequenceEqual(manifest)
            || !await PhoneRecoveries.ProvesCodeAsync(context, request, pin.KeyEpoch - 1, userId, cancellationToken)
            || PhoneMoveSeals.Rows(userId, PhoneMoveSeals.KeysOf(pin), request.Seals, request.Recovery) is not { } rows)
        {
            return false;
        }

        // A recovery device unpaired meanwhile (its secret reused, say) recovers nothing: every other phone stays paired.
        if (!await OnlyPhone.MakeAsync(context, due.DeviceId, now, cancellationToken))
        {
            return false;
        }

        context.PhoneKeySeals.AddRange(rows);

        await context.PhoneRecoveries.ExecuteDeleteAsync(cancellationToken);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.RecoveryDone, now, deviceId: due.DeviceId));
        return true;
    }

    // What the seals are checked against: the identity key, key epoch, phone and groups the intake just took.
    private async Task EndAsync(Guid userId, NoticeKind? notice, DateTimeOffset now, CancellationToken cancellationToken)
    {
        anchors.EndRecovery(userId);
        if (notice is not { } kind)
        {
            return;
        }

        await using var context = contexts.For(userId);
        await context.PhoneRecoveries.ExecuteDeleteAsync(cancellationToken);
        context.Notices.Add(NoticeRows.New(userId, kind, now));
        await context.SaveChangesAsync(cancellationToken);
    }
}
