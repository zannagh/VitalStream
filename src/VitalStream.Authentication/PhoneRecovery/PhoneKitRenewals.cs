// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// A lost recovery kit (docs/phone-keys.md, a new kit): the pinned phone signs a change 4 with a new identity key, new group
/// keys and a new RK, and sends it with the new epoch's seals and a new recovery seal. With the owner's proof of the current
/// code over it (the kit was only seen, not lost) it is taken at once, in the manifest intake's transaction, with its phone
/// and freeze rules. Without it (the kit is really lost) it waits 24 hours (<see cref="PendingKitRenewals"/>): otherwise a
/// thief with the phone, its passcode and a passkey could make a kit of their own and move the keys with it.
/// </summary>
public sealed class PhoneKitRenewals(PhoneManifestIntake intake, PendingKitRenewals pending, ManifestAnchors anchors, TimeProvider time)
{
    /// <summary>The seals do not fit the change, or the change starts no new key epoch.</summary>
    public const string SealsReason = "seals";

    /// <summary>
    /// A recovery waits: it goes first. The owner cancels it on the phone (which also blocks new ones for a week), then
    /// makes the new kit.
    /// </summary>
    public const string RecoveryWaitingReason = "recovery_waiting";

    /// <summary>The proof does not match the current recovery code.</summary>
    public const string CodeReason = "code";

    public async Task<KitRenewalResult> RenewAsync(Guid userId, Guid deviceId, KitRenewalRequest? request, CancellationToken cancellationToken)
    {
        if (request is not { Manifest.Length: > 0, Seals: not null, Recovery: not null })
        {
            return new KitRenewalResult(PhoneIntakeResult.Of(PhoneIntakeOutcome.BadRequest));
        }

        if (request.Proof is null)
        {
            return await pending.RequestAsync(userId, deviceId, request, cancellationToken);
        }

        string? refusal = null;
        var result = await intake.AcceptWithAsync(
            userId,
            deviceId,
            request.Manifest,
            async (context, pin) =>
            {
                refusal = await RefusalAsync(context, userId, deviceId, pin, request, cancellationToken);
                return refusal is null && await KitSeals.StoreAsync(context, userId, deviceId, pin, request, time.GetUtcNow(), cancellationToken);
            },
            cancellationToken);
        if (result.Outcome == PhoneIntakeOutcome.Accepted)
        {
            anchors.EndKitRenewal(userId);
        }

        return new KitRenewalResult(
            result.Reason == PhoneManifestIntake.RecoveryChangedReason ? PhoneIntakeResult.Refused(refusal ?? SealsReason) : result);
    }

    public override string ToString() => nameof(PhoneKitRenewals);

    // Under the account's lock: a recovery cannot start or be carried out meanwhile, so a renewal never ends one; the proof
    // is checked against the verifier of the epoch the change leaves.
    private async Task<string?> RefusalAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, PhoneManifestPin pin, KitRenewalRequest request, CancellationToken cancellationToken) =>
        anchors.RecoveryOf(userId) is not null || await context.PhoneRecoveries.AnyAsync(cancellationToken) ? RecoveryWaitingReason
        : pin.Phone.PhoneId != deviceId ? SealsReason
        : !await PhoneRecoveries.ProvesCodeAsync(
            context, new RecoveryRequest(request.Manifest, request.Proof, request.Seals, request.Recovery), pin.KeyEpoch - 1, userId, cancellationToken)
            ? CodeReason
        : null;
}
