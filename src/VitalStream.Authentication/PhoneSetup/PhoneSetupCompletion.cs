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
/// account ready, with the public halves of the groups it lists (no private half: the phone holds those); the anchor
/// proposes the genesis (no head expected, the account's opt-in recorded) before the commit and confirms it after
/// (<see cref="PhoneManifestIntake"/>). Only after the commit does the phone's grant stop being a setup grant
/// (<see cref="SetupPhonePromotion"/>), so a failure anywhere before leaves the grant as it was and the request can be sent
/// again; once the account is ready, any later <c>setup/complete</c> or phone-manifest read from that phone promotes it.
/// </summary>
public sealed class PhoneSetupCompletion(PhoneManifestIntake intake, DeviceGrants grants, SetupPhonePromotion promotion, TimeProvider time)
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
        // Finished already (its reply may have been lost): whatever this request carries, the phone is promoted and told so.
        if (await promotion.SettleAsync(userId, deviceId, cancellationToken) is { } settled)
        {
            return new PhoneIntakeResult(PhoneIntakeOutcome.Accepted, settled.Pin.Counter, settled.Pin.ManifestHash);
        }

        if (manifest is null)
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.BadRequest);
        }

        var (rows, groups, refusal) = Prepare(userId, deviceId, manifest, seals, recovery);
        if (refusal is not null)
        {
            return refusal;
        }

        var result = await intake.AcceptWithAsync(
            userId,
            deviceId,
            manifest,
            (context, pin) => StoreAsync(context, userId, deviceId, rows!, groups!, cancellationToken),
            cancellationToken);

        // The genesis this phone signed is the account's committed one: a promotion that does not happen is no success.
        if (result.Outcome == PhoneIntakeOutcome.Accepted && await promotion.SettleAsync(userId, deviceId, cancellationToken) is null)
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.Unavailable);
        }

        return result is { Outcome: PhoneIntakeOutcome.Refused, Reason: PhoneManifestIntake.RecoveryChangedReason }
            ? PhoneIntakeResult.Refused(NotWaitingReason)
            : result;
    }

    // The genesis checked on its own (the intake checks it again under the lock), and the rows it brings.
    private (IReadOnlyList<PhoneKeySealRow>? Rows, List<GroupKey>? Groups, PhoneIntakeResult? Refusal) Prepare(
        Guid userId,
        Guid deviceId,
        byte[] manifest,
        IReadOnlyList<MoveSeal>? seals,
        MoveRecovery? recovery)
    {
        PhoneManifest genesis;
        try
        {
            genesis = PhoneManifestVerifier.VerifyGenesis(manifest, userId, time.GetUtcNow()).Manifest;
        }
        catch (PhoneManifestException exception)
        {
            return (null, null, PhoneIntakeResult.Refused(exception.Refusal.ToString()));
        }

        if (genesis.SigningPhoneId != deviceId)
        {
            return (null, null, PhoneIntakeResult.Refused(NotThePhoneReason));
        }

        var rows = PhoneMoveSeals.Rows(userId, genesis, seals, recovery);
        var groups = GroupRows(userId, genesis);
        return rows is null || groups is null ? (null, null, PhoneIntakeResult.Refused(SealsReason)) : (rows, groups, null);
    }

    // The public halves of the listed groups, so paths that go over every group of the account see them before anything
    // is uploaded to them; null when a group name is not one of ours.
    private static List<GroupKey>? GroupRows(Guid userId, PhoneManifest genesis)
    {
        var rows = new List<GroupKey>();
        foreach (var group in genesis.Groups)
        {
            if (!TypeGroupNames.TryParse(group.Group, out var parsed) || group.GroupEpoch is < 1 or > int.MaxValue)
            {
                return null;
            }

            rows.Add(new GroupKey { UserId = userId, Group = parsed, GroupEpoch = (int)group.GroupEpoch, PublicKey = group.PublicKey, WrappedPrivateKey = [] });
        }

        return rows;
    }

    // In the intake's transaction, under the account lock, before the anchor's proposal.
    private async Task<bool> StoreAsync(
        VitalStreamDbContext context,
        Guid userId,
        Guid deviceId,
        IReadOnlyList<PhoneKeySealRow> rows,
        IReadOnlyList<GroupKey> groups,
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
        context.GroupKeys.AddRange(groups);
        user.AccountState = AccountState.Ready;
        user.AccountStateSince = time.GetUtcNow();
        user.FirstReadyAt ??= user.AccountStateSince;
        return true;
    }
}
