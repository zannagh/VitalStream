// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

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
/// A lost recovery kit (docs/phone-keys.md, a new kit): the pinned phone signs a change 4 with a new identity key, new group
/// keys and a new RK, and sends it with the new epoch's seals and a new recovery seal. All of it is taken in the manifest
/// intake's transaction, with its phone and freeze rules; the recovery seals of earlier epochs are deleted, so the lost
/// kit's code opens nothing the server keeps.
/// </summary>
public sealed class PhoneKitRenewals(PhoneManifestIntake intake, ManifestAnchors anchors, TimeProvider time)
{
    /// <summary>The seals do not fit the change, or the change starts no new key epoch.</summary>
    public const string SealsReason = "seals";

    /// <summary>
    /// A recovery waits: it goes first. The owner cancels it on the phone (which also blocks new ones for a week), then
    /// makes the new kit.
    /// </summary>
    public const string RecoveryWaitingReason = "recovery_waiting";

    public async Task<PhoneIntakeResult> RenewAsync(Guid userId, Guid deviceId, KitRenewalRequest? request, CancellationToken cancellationToken)
    {
        if (request is not { Manifest.Length: > 0, Seals: not null, Recovery: not null })
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.BadRequest);
        }

        string? refusal = null;
        var result = await intake.AcceptWithAsync(
            userId,
            deviceId,
            request.Manifest,
            async (context, pin) =>
            {
                refusal = await RefusalAsync(context, userId, deviceId, pin, cancellationToken);
                return refusal is null && await StoreAsync(context, userId, deviceId, pin, request, cancellationToken);
            },
            cancellationToken);
        return result.Reason == PhoneManifestIntake.RecoveryChangedReason ? PhoneIntakeResult.Refused(refusal ?? SealsReason) : result;
    }

    public override string ToString() => nameof(PhoneKitRenewals);

    // Under the account's lock: a recovery cannot start or be carried out meanwhile, so a renewal never ends one.
    private async Task<string?> RefusalAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, PhoneManifestPin pin, CancellationToken cancellationToken) =>
        anchors.RecoveryOf(userId) is not null || await context.PhoneRecoveries.AnyAsync(cancellationToken) ? RecoveryWaitingReason
        : pin.Phone.PhoneId != deviceId ? SealsReason
        : null;

    private async Task<bool> StoreAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, PhoneManifestPin pin, KitRenewalRequest request, CancellationToken cancellationToken)
    {
        // The phone keeps its place, and the epoch must be new: no seals of it yet.
        if (pin.Phone.PhoneId != deviceId
            || await context.PhoneKeySeals.AnyAsync(s => s.KeyEpoch == pin.KeyEpoch, cancellationToken)
            || PhoneMoveSeals.Rows(userId, PhoneMoveSeals.KeysOf(pin), request.Seals, request.Recovery) is not { } rows)
        {
            return false;
        }

        await context.PhoneKeySeals.Where(s => s.IsRecovery && s.KeyEpoch < pin.KeyEpoch).ExecuteDeleteAsync(cancellationToken);
        context.PhoneKeySeals.AddRange(rows);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.RecoveryKitRenewed, time.GetUtcNow(), deviceId: deviceId));
        return true;
    }
}
