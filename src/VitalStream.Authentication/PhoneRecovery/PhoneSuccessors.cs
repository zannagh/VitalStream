// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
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
/// the new phone's QR code (<see cref="HandOffAsync"/>); the new phone then sends a change 3 naming itself as the only
/// phone, co-signed by the pinned phone, with the new epoch's seals (<see cref="TakeOverAsync"/>). The intake takes it under
/// its rules (not while frozen), and in the same transaction the seals are stored, the earlier recovery seals deleted,
/// the new phone made the phone and every other unpaired. Every device asks the owner to confirm such a change.
/// </summary>
public sealed class PhoneSuccessors(
    BoundContextFactory contexts, PhoneManifestIntake intake, PhoneHandoffs handoffs, ManifestAnchors anchors, DeviceGrants grants, TimeProvider time)
{
    public const string NoHandoffReason = "no_handoff";
    public const string NotCoSignedReason = "not_cosigned";
    public const string SealsReason = "seals";
    public const string RecoveryWaitingReason = "recovery_waiting";

    /// <summary>The most a sealed handoff may hold: the identity key, RK and every history key, with HPKE's tag.</summary>
    private const int MaxSealed = 64 * 1024;

    /// <summary>
    /// From the pinned phone: keeps <paramref name="upload"/> for the account's recovery device for 15 minutes. False when the
    /// caller is not the pinned phone or the target is not the account's recovery device.
    /// </summary>
    public async Task<bool> HandOffAsync(Guid userId, Guid deviceId, PhoneHandoffUpload? upload, CancellationToken cancellationToken)
    {
        if (upload is not { Enc.Length: 32, Ciphertext.Length: > 0 and <= MaxSealed } || !grants.IsRecovery(upload.ToDeviceId, userId))
        {
            return false;
        }

        await using var context = contexts.For(userId);
        var pin = await context.Users.Where(PhoneKeyedAccount.Rule).Select(u => u.PhonePin).SingleOrDefaultAsync(cancellationToken);
        if (pin is null || PhoneManifestPinCodec.Decode(pin)?.Phone.PhoneId != deviceId)
        {
            return false;
        }

        handoffs.Put(userId, upload.ToDeviceId, upload.Enc!, upload.Ciphertext!);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.PhoneKeysHandedOver, time.GetUtcNow(), deviceId: upload.ToDeviceId));
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>From the new phone: the change 3 that makes it the phone. Refused with a reason, storing nothing, unless it fits.</summary>
    public async Task<PhoneIntakeResult> TakeOverAsync(Guid userId, Guid deviceId, KitRenewalRequest? request, CancellationToken cancellationToken)
    {
        if (request is not { Manifest.Length: > 0, Seals: not null, Recovery: not null })
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.BadRequest);
        }

        if (handoffs.Find(userId, deviceId) is null)
        {
            return PhoneIntakeResult.Refused(NoHandoffReason);
        }

        if (!NamesOnly(request.Manifest, deviceId))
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
                refusal = anchors.RecoveryOf(userId) is not null || await context.PhoneRecoveries.AnyAsync(cancellationToken) ? RecoveryWaitingReason : null;
                return refusal is null && await StoreAsync(context, userId, deviceId, pin, request, cancellationToken);
            },
            cancellationToken);
        if (result.Outcome == PhoneIntakeOutcome.Accepted)
        {
            handoffs.End(userId);
        }

        return result.Reason == PhoneManifestIntake.RecoveryChangedReason ? PhoneIntakeResult.Refused(refusal ?? SealsReason) : result;
    }

    public override string ToString() => nameof(PhoneSuccessors);

    // A routine change 3, co-signed (the chain checks the co-signature against the pinned upload key), naming only this device.
    private static bool NamesOnly(byte[] signed, Guid deviceId)
    {
        try
        {
            var (manifest, coSigned) = PhoneManifestVerifier.ReadUnchecked(signed);
            return manifest.Change == KeyChange.Rotation && coSigned && manifest.SigningPhoneId == deviceId
                && manifest.Phones is [{ } only] && only.PhoneId == deviceId;
        }
        catch (PhoneManifestException)
        {
            return false;
        }
    }

    private async Task<bool> StoreAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, PhoneManifestPin pin, KitRenewalRequest request, CancellationToken cancellationToken)
    {
        if (pin.Phone.PhoneId != deviceId
            || await context.PhoneKeySeals.AnyAsync(s => s.KeyEpoch == pin.KeyEpoch, cancellationToken)
            || PhoneMoveSeals.Rows(userId, PhoneMoveSeals.KeysOf(pin), request.Seals, request.Recovery) is not { } rows)
        {
            return false;
        }

        var now = time.GetUtcNow();
        await context.PhoneKeySeals.Where(s => s.IsRecovery && s.KeyEpoch < pin.KeyEpoch).ExecuteDeleteAsync(cancellationToken);
        context.PhoneKeySeals.AddRange(rows);
        await OnlyPhone.MakeAsync(context, grants, userId, deviceId, now, cancellationToken);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.PhoneReplaced, now, deviceId: deviceId));
        return true;
    }
}
