// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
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
/// The recovery of a lost phone (docs/phone-keys.md, recovery). The recovery device opens the seal with the recovery code
/// on the phone, RK opens the old identity key, and it signs a change 4 naming itself as the phone; it proves the code
/// with a MAC over the change 4 keyed by the code's verifier (the code never leaves the phone). The request then waits 24
/// hours, announced to the web and the old phone (<see cref="PhoneRecoveryControls"/> cancels it). A freeze does not stop
/// it: the pinned phone's cancel, the seven days without recoveries after it, and its rotation of the recovery code do.
/// The anchor holds the whole request's hash, the device and the time, so the database alone neither shortens nor swaps it.
/// </summary>
public sealed class PhoneRecoveries(
    BoundContextFactory contexts, ManifestAnchors anchors, DeviceGrants grants, TimeProvider time)
{
    public const string UnpairPendingReason = "unpair_pending";

    public static readonly TimeSpan Wait = TimeSpan.FromHours(24);

    public async Task<RecoveryResult> RequestAsync(Guid userId, Guid deviceId, RecoveryRequest? request, CancellationToken cancellationToken)
    {
        if (request is not { Manifest.Length: > 0 and <= 64 * 1024, Proof.Length: 32, Seals: not null, Recovery: not null })
        {
            return new RecoveryResult(RecoveryOutcome.BadRequest);
        }

        if (!grants.IsRecovery(deviceId, userId))
        {
            return RecoveryResult.Refused("not_recovery_device");
        }

        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(() => AttemptAsync(userId, deviceId, request, cancellationToken));
    }

    public override string ToString() => nameof(PhoneRecoveries);

    /// <summary>
    /// Whether the request's proof is the MAC of its change 4 under the verifier of the recovery seal of
    /// <paramref name="keyEpoch"/>, as stored now: after the phone rotated the code, an old proof no longer counts.
    /// </summary>
    internal static async Task<bool> ProvesCodeAsync(
        VitalStreamDbContext context, RecoveryRequest request, long keyEpoch, Guid userId, CancellationToken cancellationToken)
    {
        var seal = await context.PhoneKeySeals.AsNoTracking()
            .SingleOrDefaultAsync(s => s.IsRecovery && s.KeyEpoch == keyEpoch, cancellationToken);
        return seal is { RecoveryId: { } recoveryId, Verifier: { } verifier } && request is { Manifest: { } manifest, Proof: { } proof }
            && RecoveryVerifier.ProofMatches(verifier, userId, recoveryId, manifest, proof);
    }

    private async Task<RecoveryResult> AttemptAsync(Guid userId, Guid deviceId, RecoveryRequest request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null || !await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return new RecoveryResult(RecoveryOutcome.NotPhoneAccount);
        }

        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        if (!vouched || head is null)
        {
            return new RecoveryResult(RecoveryOutcome.Unavailable);
        }

        var (manifest, reason) = Verify(request, head.Pin, deviceId, now);

        // The phone's 7-day block does not hold while a new kit made without the code waits: the owner's kit stops it.
        reason ??= anchors.RecoveryBlockedUntil(userId, now) is not null && anchors.KitRenewalOf(userId) is null ? "blocked" : null;

        // One waits at a time: while an unpairing of the phone is held, the phone may still refuse it, and a recovery would
        // unpair that phone regardless.
        reason ??= anchors.PhoneUnpairOf(userId) is not null ? UnpairPendingReason : null;
        reason ??= await ProvesCodeAsync(context, request, head.Pin.KeyEpoch, userId, cancellationToken) ? null : "code";
        reason ??= PhoneMoveSeals.Rows(userId, manifest!, request.Seals, request.Recovery) is null ? "seals" : null;
        if (reason is not null)
        {
            return RecoveryResult.Refused(reason);
        }

        var hash = SHA256.HashData(request.Manifest!);
        if (await context.PhoneRecoveries.AsNoTracking().SingleOrDefaultAsync(cancellationToken) is { } waiting)
        {
            return waiting.ManifestHash.AsSpan().SequenceEqual(hash) && waiting.DeviceId == deviceId
                ? new RecoveryResult(RecoveryOutcome.Waiting, waiting.RequestedAt + Wait)
                : RecoveryResult.Refused("pending");
        }

        var stored = JsonSerializer.SerializeToUtf8Bytes(request);
        anchors.RecordRecovery(userId, new PhoneRecoveryAnchor(Convert.ToHexStringLower(SHA256.HashData(stored)), deviceId, now));
        context.PhoneRecoveries.Add(new PhoneRecoveryRow
        {
            UserId = userId, DeviceId = deviceId, ManifestHash = hash, Request = stored, RequestedAt = now,
        });
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.RecoveryRequested, now, deviceId: deviceId));

        // A recovery with the current code cancels a new kit made without it.
        var kitCancelled = await PendingKitRenewals.CancelInAsync(context, anchors, userId, now, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (kitCancelled)
        {
            anchors.EndKitRenewal(userId);
        }

        return new RecoveryResult(RecoveryOutcome.Waiting, now + Wait);
    }

    // A change 4 after the pinned manifest, naming this device as the phone.
    private static (PhoneManifest? Manifest, string? Reason) Verify(RecoveryRequest request, PhoneManifestPin pin, Guid deviceId, DateTimeOffset now)
    {
        try
        {
            var manifest = PhoneManifestVerifier.Verify(request.Manifest!, pin, now).Manifest;
            return manifest.Change != KeyChange.RotationForCause ? (null, "change")
                : manifest.Phones.Count != 1 || manifest.Phones[0].PhoneId != deviceId ? (null, "phone")
                : (manifest, null);
        }
        catch (PhoneManifestException exception)
        {
            return (null, exception.Refusal.ToString());
        }
    }
}
