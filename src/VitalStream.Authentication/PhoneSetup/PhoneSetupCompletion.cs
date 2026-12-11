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
/// (<see cref="PhoneManifestIntake"/>). Only after the commit does the phone's grant stop being a setup grant, so a failure
/// anywhere before leaves the grant as it was and the same request can be sent again; one that committed but did not get
/// that far is promoted by the retry, which the intake answers from the stored genesis.
/// </summary>
public sealed class PhoneSetupCompletion(BoundContextFactory contexts, PhoneManifestIntake intake, DeviceGrants grants, TimeProvider time)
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

        var groups = GroupRows(userId, genesis);
        if (groups is null)
        {
            return PhoneIntakeResult.Refused(SealsReason);
        }

        var result = await intake.AcceptWithAsync(
            userId,
            deviceId,
            manifest,
            (context, pin) => StoreAsync(context, userId, deviceId, rows, groups, cancellationToken),
            cancellationToken);
        if (result.Outcome == PhoneIntakeOutcome.Accepted)
        {
            // The genesis this phone signed is the account's committed one (stored now, or by an earlier attempt).
            await PromoteAsync(userId, deviceId, cancellationToken);
        }

        return result is { Outcome: PhoneIntakeOutcome.Refused, Reason: PhoneManifestIntake.RecoveryChangedReason }
            ? PhoneIntakeResult.Refused(NotWaitingReason)
            : result;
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
        return true;
    }

    private async Task PromoteAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var device = await context.Devices.AsNoTracking()
            .SingleOrDefaultAsync(d => d.Id == deviceId && d.RevokedAt == null, cancellationToken);
        if (device is not null && await context.Users.AnyAsync(u => u.AccountState == AccountState.Ready, cancellationToken))
        {
            grants.PromoteSetupPhone(deviceId, userId, device.PublicKey);
        }
    }
}
