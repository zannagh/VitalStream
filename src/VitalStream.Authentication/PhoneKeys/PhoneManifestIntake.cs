// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>
/// Takes phone-signed manifests for an account whose phone holds the keys (docs/phone-keys.md): checks them in order
/// against the stored pin the anchor vouches for (<see cref="PhoneManifestChain"/>), stores the new ones with the new pin
/// in one transaction under the account's row lock, and anchors the new head before the commit. At most
/// <see cref="MaxPerRequest"/> manifests per request and <see cref="MaxPerDay"/> new ones per account a day, since every
/// accepted manifest grows what each device remembers of the account.
/// </summary>
public sealed class PhoneManifestIntake(BoundContextFactory contexts, ManifestAnchors anchors, TimeProvider time)
{
    /// <summary>The phone keeps up to 16 waiting manifests and sends them with one more at most.</summary>
    public const int MaxPerRequest = 17;

    /// <summary>New manifests an account may add in any 24 hours.</summary>
    public const int MaxPerDay = 32;

    /// <summary>The refusal while the owner froze the phone keys.</summary>
    public const string FrozenReason = "Frozen";

    /// <summary>The refusal of a change of identity key or phone sent by another device than the pinned phone.</summary>
    public const string NotThePhoneReason = "NotThePhone";

    /// <summary>
    /// The refusal of a new key epoch through the plain intake: a change of keys comes only with its seals, through the move,
    /// the recovery or the new-kit endpoint, or the server would trust an identity key nobody holds.
    /// </summary>
    public const string KeyEpochReason = "KeyEpoch";

    /// <summary>
    /// The refusal of a change 0 that lists a group the pin did not, while no seal of that key is stored at the key epoch
    /// (<see cref="PhoneGroupSeals"/>): recovery, a new phone and the next kit could never open it.
    /// </summary>
    public const string SealsReason = "seals";

    /// <summary>The refusal of a recovery that no longer fits once checked under the lock.</summary>
    public const string RecoveryChangedReason = "RecoveryChanged";

    /// <summary>
    /// Takes manifests from the account's device <paramref name="deviceId"/>. A run that changes the identity key or the
    /// phone (change 3 or 4) is taken only from the pinned phone's own device; a recovery comes through
    /// <see cref="AcceptRecoveryAsync"/> instead.
    /// </summary>
    public async Task<PhoneIntakeResult> AcceptAsync(Guid userId, Guid deviceId, IReadOnlyList<byte[]>? manifests, CancellationToken cancellationToken)
    {
        if (manifests is null || manifests.Count is 0 or > MaxPerRequest || manifests.Any(m => m is null))
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.BadRequest);
        }

        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () => await AttemptAsync(userId, deviceId, manifests, null, IntakeRole.Phone, cancellationToken));
    }

    /// <summary>
    /// Takes one manifest from the pinned phone with <paramref name="alsoStore"/> run in the same transaction before the
    /// anchor proposal (a new kit's seals): the phone and freeze rules of <see cref="AcceptAsync"/> apply, and false from
    /// <paramref name="alsoStore"/> leaves nothing behind (<see cref="RecoveryChangedReason"/>).
    /// </summary>
    public async Task<PhoneIntakeResult> AcceptWithAsync(
        Guid userId, Guid deviceId, byte[] manifest, Func<VitalStreamDbContext, PhoneManifestPin, Task<bool>> alsoStore, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () => await AttemptAsync(userId, deviceId, [manifest], alsoStore, IntakeRole.Phone, cancellationToken));
    }

    /// <summary>
    /// Takes the change 3 that moves the keys to a new phone, from that new phone (<paramref name="deviceId"/>), not the
    /// pinned one: the pinned phone's co-signature, which the shared verifier checks, is its agreement, and
    /// <paramref name="alsoStore"/> checks the rest in the same transaction. A freeze still refuses it.
    /// </summary>
    public async Task<PhoneIntakeResult> AcceptSuccessorAsync(
        Guid userId, Guid deviceId, byte[] manifest, Func<VitalStreamDbContext, PhoneManifestPin, Task<bool>> alsoStore, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () => await AttemptAsync(userId, deviceId, [manifest], alsoStore, IntakeRole.Successor, cancellationToken));
    }

    /// <summary>
    /// Takes a recovery's change 4 after its wait: like <see cref="AcceptAsync"/>, but through a freeze (the recovery
    /// proved the code), and with <paramref name="alsoStore"/> run in the same transaction before the anchor proposal.
    /// </summary>
    public async Task<PhoneIntakeResult> AcceptRecoveryAsync(
        Guid userId, byte[] manifest, Func<VitalStreamDbContext, PhoneManifestPin, Task<bool>> alsoStore, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () => await AttemptAsync(userId, null, [manifest], alsoStore, IntakeRole.Recovery, cancellationToken));
    }

    private async Task<PhoneIntakeResult> AttemptAsync(
        Guid userId,
        Guid? deviceId,
        IReadOnlyList<byte[]> manifests,
        Func<VitalStreamDbContext, PhoneManifestPin, Task<bool>>? alsoStore,
        IntakeRole role,
        CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null)
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.NotPhoneAccount);
        }

        var user = await context.Users.SingleAsync(cancellationToken);
        if (user.KeyAuthority != KeyAuthority.Phone)
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.NotPhoneAccount);
        }

        // Moving an account from server-made keys to its phone comes with the recovery path.
        if (user.Manifest is not null)
        {
            return PhoneIntakeResult.Refused(PhoneIntakeResult.HandoverReason);
        }

        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, user.PhonePin, cancellationToken);
        if (!vouched)
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.Unavailable);
        }

        var now = time.GetUtcNow();
        var hashes = manifests.Select(SHA256.HashData).ToList();
        var stored = (await context.PhoneManifests.Where(r => hashes.Contains(r.Hash)).Select(r => r.Hash).ToListAsync(cancellationToken))
            .Select(Convert.ToHexStringLower).ToHashSet(StringComparer.Ordinal);
        try
        {
            var (added, pin) = PhoneManifestChain.Apply(userId, head?.Pin, manifests, stored, now);

            // A change of identity key or phone comes only from the pinned phone, and not while the owner froze the keys.
            var changes = head is not null && pin is not null
                && (!pin.IdentityPublicKey.AsSpan().SequenceEqual(head.Pin.IdentityPublicKey) || pin.Phone.PhoneId != head.Pin.Phone.PhoneId);
            if (role == IntakeRole.Phone && changes && deviceId != head!.Pin.Phone.PhoneId)
            {
                return PhoneIntakeResult.Refused(NotThePhoneReason);
            }

            if (role != IntakeRole.Recovery && changes && anchors.PhoneFrozenUntil(userId, now) is not null)
            {
                return PhoneIntakeResult.Refused(FrozenReason);
            }

            if (alsoStore is null && head is not null && pin is not null && pin.KeyEpoch != head.Pin.KeyEpoch)
            {
                return PhoneIntakeResult.Refused(KeyEpochReason);
            }

            if (alsoStore is null && head is not null && !await NewGroupsSealedAsync(context, head.Pin, added, cancellationToken))
            {
                return PhoneIntakeResult.Refused(SealsReason);
            }

            return added.Count == 0
                ? Head(head!.Pin)
                : await StoreAsync(context, transaction, user, head, added, pin!, alsoStore, now, cancellationToken);
        }
        catch (PhoneManifestException exception)
        {
            return PhoneIntakeResult.Refused(exception.Refusal.ToString());
        }
    }

    private async Task<PhoneIntakeResult> StoreAsync(
        VitalStreamDbContext context,
        IDbContextTransaction transaction,
        User user,
        PhoneManifestHead? head,
        IReadOnlyList<byte[]> added,
        PhoneManifestPin pin,
        Func<VitalStreamDbContext, PhoneManifestPin, Task<bool>>? alsoStore,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var since = now - TimeSpan.FromDays(1);
        if (await context.PhoneManifests.CountAsync(r => r.ReceivedAt > since, cancellationToken) + added.Count > MaxPerDay)
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.TooMany);
        }

        var counter = pin.Counter - added.Count;
        context.PhoneManifests.AddRange(added.Select(signed => new PhoneManifestRow
        {
            UserId = user.Id,
            Counter = ++counter,
            Signed = signed,
            Hash = SHA256.HashData(signed),
            ReceivedAt = now,
        }));
        user.PhonePin = PhoneManifestPinCodec.Encode(pin);
        await context.SaveChangesAsync(cancellationToken);
        await PhoneMovePause.PauseEndedGrantsAsync(context, pin, now, cancellationToken);
        if (alsoStore is not null)
        {
            // A recovery is checked again under the lock, a new kit's seals against the new pin; false leaves nothing of
            // this run behind.
            if (!await alsoStore(context, pin))
            {
                return PhoneIntakeResult.Refused(RecoveryChangedReason);
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        var anchor = new PhoneAnchor(pin.Counter, pin.ManifestHash, SHA256.HashData(user.PhonePin));
        try
        {
            anchors.ProposePhone(user.Id, anchor, head?.Anchor);
        }
        catch (InvalidOperationException)
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.Unavailable);
        }

        await transaction.CommitAsync(cancellationToken);
        anchors.ConfirmPhone(user.Id, anchor);
        return Head(pin);
    }

    // Every group a manifest of the run lists and the stored pin did not (by name, epoch and key) must have its seal stored
    // at the manifest's key epoch: also one a later manifest of the run lists again with another key, or the earlier key
    // would be anchored without a seal. The plain intake keeps the key epoch, so these are the seals a recovery reads.
    private static async Task<bool> NewGroupsSealedAsync(
        VitalStreamDbContext context, PhoneManifestPin before, IReadOnlyList<byte[]> added, CancellationToken cancellationToken)
    {
        foreach (var signed in added)
        {
            // Apply has checked every one of them already; this only reads what each lists.
            var (manifest, _) = PhoneManifestVerifier.ReadUnchecked(signed);
            var listed = manifest.Groups.Where(g => !before.Listed.Any(b => b.Group == g.Group && b.GroupEpoch == g.GroupEpoch
                && b.PublicKey.AsSpan().SequenceEqual(g.PublicKey)));
            foreach (var group in listed)
            {
                var seal = await context.PhoneKeySeals.AsNoTracking().SingleOrDefaultAsync(
                    s => !s.IsRecovery && s.KeyEpoch == manifest.KeyEpoch && s.Target == group.Group && s.GroupEpoch == group.GroupEpoch,
                    cancellationToken);
                if (seal is null || !seal.PublicKey.AsSpan().SequenceEqual(group.PublicKey))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static PhoneIntakeResult Head(PhoneManifestPin pin) => new(PhoneIntakeOutcome.Accepted, pin.Counter, pin.ManifestHash);
}
