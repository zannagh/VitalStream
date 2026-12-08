// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// The switch to phone keys (docs/phone-keys.md): the phone's change 2 is checked against the last server manifest
/// (<see cref="PhoneManifestVerifier.VerifyHandover"/>; the phone signs it only after its owner agreed), then one
/// transaction stores it as the first phone head with its pin and seals, sets the account to phone keys, keeps the server
/// manifest as superseded, erases the old identity key and every group's private key (their public keys stay), and pauses
/// readers and webhooks for the phone to re-approve (<see cref="PhoneMovePause"/>). The
/// anchor proposes the head for the noted move before the commit; once it is committed the anchor records the move for
/// good. The unlocked sessions of the account are locked after, so the old keys leave memory too.
/// </summary>
public sealed class PhoneMoveSwitch(
    BoundContextFactory contexts,
    ManifestAnchors anchors,
    KeyVault vault,
    PendingPhoneMoves moves,
    IOptions<PhoneMoveOptions> options,
    TimeProvider time)
{
    public async Task<PhoneMoveResult> CompleteAsync(
        Guid userId,
        Guid deviceId,
        PhoneMoveCompletion? request,
        CancellationToken cancellationToken)
    {
        if (!options.Value.Allows(userId))
        {
            return PhoneMoveResult.Of(PhoneMoveOutcome.NotFound);
        }

        if (request?.Manifest is null || moves.Find(userId, request.MoveId) is not { } move || move.HandedOffTo != deviceId)
        {
            return PhoneMoveResult.Of(request?.Manifest is null ? PhoneMoveOutcome.BadRequest : PhoneMoveOutcome.NotFound);
        }

        await using var outer = contexts.For(userId);
        var result = await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () => await AttemptAsync(userId, move, request, cancellationToken));
        if (result.Outcome == PhoneMoveOutcome.Done)
        {
            vault.LockUser(userId);
            moves.Remove(userId, move.MoveId);
        }

        return result;
    }

    private async Task<PhoneMoveResult> AttemptAsync(
        Guid userId,
        PendingPhoneMove move,
        PhoneMoveCompletion request,
        CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await AccountLock.TakeAsync(context, userId, cancellationToken);
        var user = await context.Users.SingleAsync(cancellationToken);
        if (user.KeyAuthority == KeyAuthority.Phone)
        {
            // Moved already (an earlier attempt committed, its reply was lost): the old keys must not stay in memory.
            vault.LockUser(userId);
            return PhoneMoveResult.Of(PhoneMoveOutcome.NotServerKeys);
        }

        if (user.KeyAuthority != KeyAuthority.Server || user.Manifest is null || user.ManifestCounter != move.OldCounter
            || !SHA256.HashData(user.Manifest).AsSpan().SequenceEqual(move.OldHash)
            || anchors.Check(userId, user.Manifest) is null)
        {
            return PhoneMoveResult.Of(PhoneMoveOutcome.NotServerKeys);
        }

        var now = time.GetUtcNow();

        // Again under the account lock: an API key, webhook, phone or context row made since the handoff must not survive.
        if (await PhoneMoveGuards.RefusalAsync(context, user, move.HandedOffTo, now, cancellationToken) is { } refusal)
        {
            return PhoneMoveResult.Of(refusal);
        }

        PhoneManifestCheck check;
        try
        {
            check = PhoneManifestVerifier.VerifyHandover(request.Manifest!, user.Manifest, ServerPin(user, now), now);
        }
        catch (PhoneManifestException exception)
        {
            return PhoneMoveResult.Refused(exception.Refusal.ToString());
        }

        var seals = PhoneMoveSeals.Rows(userId, check.Manifest, request.Seals, request.Recovery);
        if (seals is null)
        {
            return PhoneMoveResult.Refused("Seals");
        }

        var pin = check.PendingPin!.ConfirmedByOwner();
        await SwitchAsync(context, user, request.Manifest!, pin, seals, now, cancellationToken);
        return await AnchorAsync(transaction, userId, move, pin, now, cancellationToken);
    }

    private static async Task SwitchAsync(
        VitalStreamDbContext context, User user, byte[] signed, PhoneManifestPin pin, IReadOnlyList<PhoneKeySealRow> seals,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        context.PhoneManifests.Add(new PhoneManifestRow
        {
            UserId = user.Id,
            Counter = pin.Counter,
            Signed = signed,
            Hash = SHA256.HashData(signed),
            ReceivedAt = now,
        });
        context.PhoneKeySeals.AddRange(seals);
        user.PhonePin = PhoneManifestPinCodec.Encode(pin);
        user.KeyAuthority = KeyAuthority.Phone;
        (user.SupersededManifest, user.SupersededAt, user.Manifest) = (user.Manifest, now, null);

        // The old private keys go; their public keys stay, so old data still names them. Every wrap of the root key or a
        // group key goes too: the passphrase and recovery wraps, and those of credentials, also expired ones.
        user.WrappedIdentityKey = null;
        await context.SaveChangesAsync(cancellationToken);
        await context.KeyWraps.ExecuteDeleteAsync(cancellationToken);

        // Sessions that record no passkey (Apple sign-ins, and those from before sessions recorded it) end here: on a
        // phone-keyed account a removed passkey must end every session it signed in.
        await context.Sessions.Where(s => s.PasskeyId == null).ExecuteDeleteAsync(cancellationToken);
        await PhoneMovePause.PauseClientsAsync(context, now, cancellationToken);
        await context.GroupKeys.ExecuteUpdateAsync(
            u => u.SetProperty(g => g.WrappedPrivateKey, Array.Empty<byte>()),
            cancellationToken);
    }

    private async Task<PhoneMoveResult> AnchorAsync(
        IDbContextTransaction transaction,
        Guid userId,
        PendingPhoneMove move,
        PhoneManifestPin pin,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var anchor = new PhoneAnchor(pin.Counter, pin.ManifestHash, SHA256.HashData(PhoneManifestPinCodec.Encode(pin)));
        try
        {
            anchors.ProposePhoneMove(userId, move.MoveId, anchor, now);
        }
        catch (InvalidOperationException)
        {
            return PhoneMoveResult.Of(PhoneMoveOutcome.Unavailable);
        }

        // The old keys leave memory before the commit, whatever happens to its reply or to the confirmation after it.
        vault.LockUser(userId);
        await transaction.CommitAsync(cancellationToken);
        anchors.ConfirmPhone(userId, anchor);
        return new PhoneMoveResult(PhoneMoveOutcome.Done, Value: anchor);
    }

    // The pin of the server's own last manifest, which the anchor vouches for: the handover is checked against it.
    private static ManifestPin ServerPin(User user, DateTimeOffset now)
    {
        var manifest = ManifestSigner.Decode(user.Manifest!);
        return ManifestVerifier.VerifyFirstUse(
            user.Manifest!,
            user.Id,
            SigningKeys.Fingerprint(SigningKeys.IdentityRole, manifest.IdentityPublicKey),
            SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, manifest.QueueSigningPublicKey),
            now).Pin;
    }
}
