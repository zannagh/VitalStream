// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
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
/// Moving the keys from the pinned phone to a new one (docs/phone-keys.md, a new phone). The new phone is the account's
/// recovery device (added after a passkey sign-in). The pinned phone relays its keys to it, sealed to the one-time key of
/// the new phone's QR code and signed with its upload key over the new phone's id and upload key from that code
/// (<see cref="HandOffAsync"/>). The new phone then sends a change 3 naming itself (that upload key) as the only phone,
/// co-signed with the old upload key, and the owner's proof of the current recovery code over it, as for a recovery
/// (<see cref="TakeOverAsync"/>): a stolen phone and a stolen passkey are not enough. The intake takes it under its rules
/// (not while frozen); under the account's lock the handoff is checked and ended, the proof checked, and only then are the
/// seals stored, the earlier recovery seals deleted, the new phone made the phone and every other unpaired; the device grant
/// file follows the commit (<see cref="TakeoverSettlement"/>).
/// </summary>
public sealed class PhoneSuccessors(
    BoundContextFactory contexts,
    PhoneManifestIntake intake,
    PhoneHandoffs handoffs,
    ManifestAnchors anchors,
    DeviceGrants grants,
    TakeoverSettlement settlement,
    TimeProvider time)
{
    public const string NoHandoffReason = "no_handoff";
    public const string NotCoSignedReason = "not_cosigned";
    public const string NotTheHandedPhoneReason = "not_handed_phone";
    public const string CodeReason = "code";
    public const string SealsReason = "seals";
    public const string RecoveryWaitingReason = "recovery_waiting";
    public const string KitPendingReason = "kit_pending";

    /// <summary>The most a sealed handoff may hold: the identity key, RK, the upload key and every history key, with HPKE's tag.</summary>
    private const int MaxSealed = 64 * 1024;

    /// <summary>
    /// From the pinned phone, signed with its upload key: keeps the handoff for the account's recovery device for 15 minutes.
    /// False when the caller is not the pinned phone, the target is not the account's recovery device, or the signature
    /// does not verify.
    /// </summary>
    public async Task<bool> HandOffAsync(Guid userId, Guid deviceId, PhoneHandoffUpload? upload, CancellationToken cancellationToken)
    {
        if (upload is not { ToUploadKey.Length: 32, Enc.Length: 32, Ciphertext.Length: > 0 and <= MaxSealed } || !grants.IsRecovery(upload.ToDeviceId, userId))
        {
            return false;
        }

        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(() => HandOffOnceAsync(userId, deviceId, upload, cancellationToken));
    }

    /// <summary>
    /// The same change 3 sent again by the phone it made the phone (its answer was lost): accepted, and the takeover finished
    /// if it was not. Null for any other device or manifest.
    /// </summary>
    public async Task<PhoneIntakeResult?> TakenOverAsync(Guid userId, Guid deviceId, HandoffChangeRequest? request, CancellationToken cancellationToken)
    {
        if (request?.Manifest is not { Length: > 0 } manifest
            || await settlement.SettleAsync(userId, deviceId, cancellationToken) is not { } head
            || !head.Pin.ManifestHash.AsSpan().SequenceEqual(SHA256.HashData(manifest)))
        {
            return null;
        }

        End(userId, deviceId, request.HandoffId);
        return new PhoneIntakeResult(PhoneIntakeOutcome.Accepted, head.Pin.Counter, head.Pin.ManifestHash);
    }

    /// <summary>From the new phone: the change 3 that makes it the phone. Refused with a reason, storing nothing, unless it fits.</summary>
    public async Task<PhoneIntakeResult> TakeOverAsync(Guid userId, Guid deviceId, HandoffChangeRequest? request, CancellationToken cancellationToken)
    {
        if (request is not { Manifest.Length: > 0, Proof.Length: 32, Seals: not null, Recovery: not null })
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.BadRequest);
        }

        if (OnlyPhoneUploadKey(request.Manifest, deviceId) is not { } uploadKey)
        {
            return PhoneIntakeResult.Refused(NotCoSignedReason);
        }

        string? refusal = null;
        var result = await intake.AcceptSuccessorAsync(
            userId,
            deviceId,
            request.Manifest,
            async (context, pin) =>
            {
                refusal = await RefusalAsync(context, userId, deviceId, pin, request, uploadKey, CancellationToken.None);
                return refusal is null && await StoreAsync(context, userId, deviceId, pin, request, CancellationToken.None);
            },
            cancellationToken);
        if (result.Outcome == PhoneIntakeOutcome.Accepted)
        {
            // Only after the commit: a failed one leaves the handoff for another try, and both phones as they were.
            if (await settlement.SettleAsync(userId, deviceId, CancellationToken.None) is null)
            {
                return PhoneIntakeResult.Of(PhoneIntakeOutcome.Unavailable);
            }

            End(userId, deviceId, request.HandoffId);
        }

        return result.Reason == PhoneManifestIntake.RecoveryChangedReason ? PhoneIntakeResult.Refused(refusal ?? SealsReason) : result;
    }

    public override string ToString() => nameof(PhoneSuccessors);

    private void End(Guid userId, Guid deviceId, Guid handoffId)
    {
        handoffs.End(userId, handoffId);
        OnlyPhone.EndHeldUnpair(anchors, userId, deviceId);
    }

    // A routine change 3, co-signed (the chain checks the co-signature against the pinned upload key), naming only this
    // device: its upload key, else null.
    private static byte[]? OnlyPhoneUploadKey(byte[] signed, Guid deviceId)
    {
        try
        {
            var (manifest, coSigned) = PhoneManifestVerifier.ReadUnchecked(signed);
            return manifest.Change == KeyChange.Rotation && coSigned && manifest.SigningPhoneId == deviceId
                && manifest.Phones is [{ } only] && only.PhoneId == deviceId
                ? only.UploadPublicKey
                : null;
        }
        catch (PhoneManifestException)
        {
            return null;
        }
    }

    private async Task<bool> HandOffOnceAsync(Guid userId, Guid deviceId, PhoneHandoffUpload upload, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await AccountLock.TakeAsync(context, userId, cancellationToken);
        var stored = await context.Users.Where(PhoneKeyedAccount.Rule).Select(u => u.PhonePin).SingleOrDefaultAsync(cancellationToken);
        var phone = stored is null ? null : PhoneManifestPinCodec.Decode(stored)?.Phone;
        if (phone is null || phone.PhoneId != deviceId
            || !PhoneHandoffSignature.IsValid(
                phone.UploadPublicKey, userId, upload.HandoffId, upload.ToDeviceId, upload.ToUploadKey!, upload.Enc!, upload.Ciphertext!,
                upload.AtMs, upload.Signature, time.GetUtcNow()))
        {
            return false;
        }

        handoffs.Put(userId, upload);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.PhoneKeysHandedOver, time.GetUtcNow(), deviceId: upload.ToDeviceId));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    // Under the account's lock, before anything is stored: the handoff this change follows, the phone it was handed to, no
    // recovery waiting, and the owner's proof of the current recovery code over the change.
    private async Task<string?> RefusalAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, PhoneManifestPin pin, HandoffChangeRequest request, byte[] uploadKey,
        CancellationToken cancellationToken)
    {
        var handoff = handoffs.Find(userId, deviceId);
        if (handoff is null || handoff.HandoffId != request.HandoffId)
        {
            return NoHandoffReason;
        }

        if (!handoff.ToUploadKey.AsSpan().SequenceEqual(uploadKey))
        {
            return NotTheHandedPhoneReason;
        }

        if (anchors.RecoveryOf(userId) is not null || await context.PhoneRecoveries.AnyAsync(cancellationToken))
        {
            return RecoveryWaitingReason;
        }

        // A new kit without proof waits: until it is carried out or cancelled, the phone does not move.
        if (anchors.KitRenewalOf(userId) is not null || await context.PhoneKitRenewals.AnyAsync(cancellationToken))
        {
            return KitPendingReason;
        }

        var seal = await context.PhoneKeySeals.AsNoTracking()
            .SingleOrDefaultAsync(s => s.IsRecovery && s.KeyEpoch == pin.KeyEpoch - 1, cancellationToken);
        return seal is { RecoveryId: { } recoveryId, Verifier: { } verifier }
            && RecoveryVerifier.PhoneChangeProofMatches(verifier, userId, recoveryId, request.HandoffId, request.Manifest!, request.Proof!)
            ? null
            : CodeReason;
    }

    private async Task<bool> StoreAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, PhoneManifestPin pin, HandoffChangeRequest request, CancellationToken cancellationToken)
    {
        if (pin.Phone.PhoneId != deviceId
            || await context.PhoneKeySeals.AnyAsync(s => s.KeyEpoch == pin.KeyEpoch, cancellationToken)
            || PhoneMoveSeals.Rows(userId, PhoneMoveSeals.KeysOf(pin), request.Seals, request.Recovery) is not { } rows)
        {
            return false;
        }

        // Only now, with the owner's proof checked: the earlier recovery seals go.
        var now = time.GetUtcNow();
        if (!await OnlyPhone.MakeAsync(context, deviceId, now, cancellationToken))
        {
            return false;
        }

        await context.PhoneKeySeals.Where(s => s.IsRecovery && s.KeyEpoch < pin.KeyEpoch).ExecuteDeleteAsync(cancellationToken);
        context.PhoneKeySeals.AddRange(rows);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.PhoneReplaced, now, deviceId: deviceId));
        return true;
    }
}
