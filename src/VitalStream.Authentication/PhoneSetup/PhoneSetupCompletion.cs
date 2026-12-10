// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneSetup;

/// <summary>
/// The end of setup under phone keys (docs/phone-keys.md, setup): the setup phone's genesis (change 1, counter 1, key epoch
/// 1, signed by that very phone; <see cref="PhoneManifestVerifier.VerifyGenesis"/>) with its key seals under the new root
/// key and the recovery seal with the code's verifier. One transaction stores the manifest and pin, the seals, and sets the
/// account ready; the anchor proposes the genesis (no head expected, the account's opt-in recorded) before the commit and
/// confirms it after (<see cref="PhoneManifestIntake"/>). The phone's grant stops being a setup grant in the same step;
/// until the commit the account is not ready, so its devices still get only the setup surface whatever the grant says.
/// A retry of the same genesis after a lost reply gets the same answer.
/// </summary>
public sealed class PhoneSetupCompletion(PhoneManifestIntake intake, DeviceGrants grants, TimeProvider time)
{
    /// <summary>The reason given when the account is not waiting for this phone's first manifest.</summary>
    public const string NotWaitingReason = "Setup";

    /// <summary>The reason given when the genesis lists another phone than the one sending it.</summary>
    public const string NotThePhoneReason = "NotThePhone";

    /// <summary>The reason given when the seals do not fit the genesis.</summary>
    public const string SealsReason = "Seals";

    public async Task<PhoneIntakeResult> CompleteAsync(
        Guid userId,
        Guid deviceId,
        byte[]? manifest,
        IReadOnlyList<MoveSeal>? seals,
        MoveRecovery? recovery,
        CancellationToken cancellationToken)
    {
        if (manifest is null)
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.BadRequest);
        }

        PhoneManifest genesis;
        try
        {
            genesis = PhoneManifestVerifier.VerifyGenesis(manifest, userId, time.GetUtcNow()).Manifest;
        }
        catch (PhoneManifestException exception)
        {
            return PhoneIntakeResult.Refused(exception.Refusal.ToString());
        }

        if (genesis.SigningPhoneId != deviceId)
        {
            return PhoneIntakeResult.Refused(NotThePhoneReason);
        }

        if (PhoneMoveSeals.Rows(userId, genesis, seals, recovery) is not { } rows)
        {
            return PhoneIntakeResult.Refused(SealsReason);
        }

        var result = await intake.AcceptWithAsync(
            userId,
            deviceId,
            manifest,
            (context, pin) => StoreAsync(context, userId, deviceId, rows, cancellationToken),
            cancellationToken);
        return result is { Outcome: PhoneIntakeOutcome.Refused, Reason: PhoneManifestIntake.RecoveryChangedReason }
            ? PhoneIntakeResult.Refused(NotWaitingReason)
            : result;
    }

    // In the intake's transaction, under the account lock, before the anchor's proposal.
    private async Task<bool> StoreAsync(
        VitalStreamDbContext context,
        Guid userId,
        Guid deviceId,
        IReadOnlyList<PhoneKeySealRow> rows,
        CancellationToken cancellationToken)
    {
        var user = await context.Users.SingleAsync(cancellationToken);
        var device = await context.Devices.AsNoTracking()
            .SingleOrDefaultAsync(d => d.Id == deviceId && d.RevokedAt == null, cancellationToken);
        if (user.AccountState != AccountState.PhonePaired || device is null || !grants.IsSetupPhone(deviceId, userId))
        {
            return false;
        }

        context.PhoneKeySeals.AddRange(rows);
        user.AccountState = AccountState.Ready;
        return grants.PromoteSetupPhone(deviceId, userId, device.PublicKey);
    }
}
