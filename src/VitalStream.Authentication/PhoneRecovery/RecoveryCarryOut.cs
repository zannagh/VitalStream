// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// Carries out a recovery whose 24 hours are over, as the anchor counts them (<see cref="PhoneRecoveries"/>): the intake
/// takes the change 4; in its transaction the new seals are stored, the recovery device becomes the phone, and every
/// other phone is unpaired. A change 4 that no longer follows the newest manifest (the old phone signed on meanwhile) is
/// dropped with a notice. The anchor forgets the recovery either way.
/// </summary>
public sealed class RecoveryCarryOut(BoundContextFactory contexts, ManifestAnchors anchors, DeviceGrants grants, PhoneManifestIntake intake, TimeProvider time)
{
    /// <summary>True when the recovery was carried out.</summary>
    public async Task<bool> RunAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (anchors.RecoveryOf(userId) is not { } due || due.RequestedAt + PhoneRecoveries.Wait > now)
        {
            return false;
        }

        PhoneRecoveryRow? row;
        await using (var context = contexts.For(userId))
        {
            row = await context.PhoneRecoveries.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        }

        var request = row is null ? null : JsonSerializer.Deserialize<RecoveryRequest>(row.Request);
        if (row is null || request?.Manifest is null || Convert.ToHexStringLower(SHA256.HashData(request.Manifest)) != due.ManifestHash)
        {
            // What the database holds is not what was asked and announced: nothing of it is carried out.
            await EndAsync(userId, NoticeKind.RecoveryStale, now, cancellationToken);
            return false;
        }

        var result = await intake.AcceptRecoveryAsync(
            userId, request.Manifest, (context, pin) => StoreAsync(context, userId, row.DeviceId, request, pin, now, cancellationToken), cancellationToken);
        await EndAsync(userId, result.Outcome == PhoneIntakeOutcome.Accepted ? null : NoticeKind.RecoveryStale, now, cancellationToken);
        return result.Outcome == PhoneIntakeOutcome.Accepted;
    }

    public override string ToString() => nameof(RecoveryCarryOut);

    private async Task StoreAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, RecoveryRequest request, PhoneManifestPin pin, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var rows = PhoneMoveSeals.Rows(userId, KeysOf(pin), request.Seals, request.Recovery)
            ?? throw new InvalidOperationException("The stored seals no longer fit the change 4.");
        context.PhoneKeySeals.AddRange(rows);
        var devices = await context.Devices.Where(d => d.RevokedAt == null).ToListAsync(cancellationToken);
        foreach (var device in devices)
        {
            if (device.Id == deviceId)
            {
                // Recorded outside Postgres before the commit, as at pairing: from now on it is the phone.
                grants.Grant(device.Id, userId, device.PublicKey);
                device.ExpiresAt = now + DevicePolicy.CredentialLifetime;
            }
            else
            {
                grants.Withdraw(device.Id, userId);
                device.RevokedAt = now;
            }
        }

        await context.PhoneRecoveries.ExecuteDeleteAsync(cancellationToken);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.RecoveryDone, now, deviceId: deviceId));
    }

    // What the seals are checked against: the identity key, key epoch, phone and groups the intake just took.
    private static PhoneManifest KeysOf(PhoneManifestPin pin) => new(
        pin.UserId, pin.KeyEpoch, pin.Counter, pin.SignedAtMs, [], KeyChange.RotationForCause, pin.IdentityPublicKey, [], [],
        pin.Phone.PhoneId, [pin.Phone], pin.Listed, []);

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
