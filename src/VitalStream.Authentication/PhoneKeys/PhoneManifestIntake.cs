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

    public async Task<PhoneIntakeResult> AcceptAsync(Guid userId, IReadOnlyList<byte[]>? manifests, CancellationToken cancellationToken)
    {
        if (manifests is null || manifests.Count is 0 or > MaxPerRequest || manifests.Any(m => m is null))
        {
            return PhoneIntakeResult.Of(PhoneIntakeOutcome.BadRequest);
        }

        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () => await AttemptAsync(userId, manifests, null, cancellationToken));
    }

    /// <summary>
    /// Takes a recovery's change 4 after its wait: like <see cref="AcceptAsync"/>, but through a freeze (the recovery
    /// proved the code), and with <paramref name="alsoStore"/> run in the same transaction before the anchor proposal.
    /// </summary>
    public async Task<PhoneIntakeResult> AcceptRecoveryAsync(
        Guid userId, byte[] manifest, Func<VitalStreamDbContext, PhoneManifestPin, Task> alsoStore, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () => await AttemptAsync(userId, [manifest], alsoStore, cancellationToken));
    }

    private async Task<PhoneIntakeResult> AttemptAsync(
        Guid userId, IReadOnlyList<byte[]> manifests, Func<VitalStreamDbContext, PhoneManifestPin, Task>? recovery, CancellationToken cancellationToken)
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

            // While the owner froze the phone keys, nothing that changes the identity key or the phone is taken here.
            if (recovery is null && anchors.PhoneFrozenUntil(userId, now) is not null && head is not null && pin is not null
                && (!pin.IdentityPublicKey.AsSpan().SequenceEqual(head.Pin.IdentityPublicKey) || pin.Phone.PhoneId != head.Pin.Phone.PhoneId))
            {
                return PhoneIntakeResult.Refused(FrozenReason);
            }

            return added.Count == 0
                ? Head(head!.Pin)
                : await StoreAsync(context, transaction, user, head, added, pin!, recovery, now, cancellationToken);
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
        Func<VitalStreamDbContext, PhoneManifestPin, Task>? recovery,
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
        if (recovery is not null)
        {
            await recovery(context, pin);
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

    private static PhoneIntakeResult Head(PhoneManifestPin pin) => new(PhoneIntakeOutcome.Accepted, pin.Counter, pin.ManifestHash);
}
