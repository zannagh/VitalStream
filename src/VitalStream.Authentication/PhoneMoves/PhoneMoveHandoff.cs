// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Hpke;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// The phone scanned the move code: the server seals the keys it holds, the old identity seed and every epoch of every
/// group key, to the phone's one-time X25519 key (<see cref="KeyHandoff"/>), straight from the web session that started
/// the move, which must still be unlocked. Nothing of them is kept elsewhere. Only for the account's one paired phone, with
/// the code used once, while the server manifest is still the one the move is bound to.
/// </summary>
public sealed class PhoneMoveHandoff(
    BoundContextFactory contexts,
    KeyVault vault,
    PendingPhoneMoves moves,
    TimeProvider time)
{
    public async Task<PhoneMoveResult> HandOffAsync(
        Guid userId,
        Guid deviceId,
        Guid moveId,
        byte[]? code,
        byte[]? phoneKey,
        CancellationToken cancellationToken)
    {
        if (code is null || phoneKey is not { Length: 32 })
        {
            return PhoneMoveResult.Of(PhoneMoveOutcome.BadRequest);
        }

        if (moves.Find(userId, moveId) is not { } move)
        {
            return PhoneMoveResult.Of(PhoneMoveOutcome.NotFound);
        }

        await using var context = contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        var now = time.GetUtcNow();
        var refusal = await RefusalAsync(context, user, move, deviceId, now, cancellationToken);
        if (refusal is not null)
        {
            return PhoneMoveResult.Of(refusal.Value);
        }

        PublicKey recipient;
        try
        {
            recipient = PublicKey.Import(KeyAgreementAlgorithm.X25519, phoneKey, KeyBlobFormat.RawPublicKey);
        }
        catch (FormatException)
        {
            return PhoneMoveResult.Of(PhoneMoveOutcome.BadRequest);
        }

        if (!moves.UseCode(move, code, deviceId))
        {
            return PhoneMoveResult.Of(PhoneMoveOutcome.BadCode);
        }

        var bound = new KeyHandoffContext(userId, move.MoveId, move.OldCounter, move.OldHash);
        var opened = vault.TryUse(move.SessionId, userId, keys => Seal(keys, user, recipient, bound), out var handoff);
        return opened && handoff is not null
            ? new PhoneMoveResult(PhoneMoveOutcome.Done, Value: handoff)
            : PhoneMoveResult.Of(PhoneMoveOutcome.Locked);
    }

    private static async Task<PhoneMoveOutcome?> RefusalAsync(
        VitalStreamDbContext context,
        User user,
        PendingPhoneMove move,
        Guid deviceId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (user.KeyAuthority != KeyAuthority.Server || user.Manifest is null
            || !SHA256.HashData(user.Manifest).AsSpan().SequenceEqual(move.OldHash) || user.ManifestCounter != move.OldCounter)
        {
            return PhoneMoveOutcome.NotServerKeys;
        }

        if (await PhoneMoveStart.HasClientsAsync(context, now, cancellationToken))
        {
            return PhoneMoveOutcome.HasClients;
        }

        var phones = await context.Devices
            .Where(d => d.RevokedAt == null && d.ExpiresAt > now)
            .Select(d => d.Id)
            .ToListAsync(cancellationToken);
        return phones.SequenceEqual([deviceId]) ? null : PhoneMoveOutcome.OtherDevices;
    }

    // Under the vault's lock: the keys must be the ones of the account's current key epoch and identity key.
    private static HpkeSealed? Seal(UnlockedKeys keys, User user, PublicKey recipient, KeyHandoffContext context)
    {
        if (keys.IdentityKey is null || keys.KeyEpoch != user.KeyEpoch
            || !keys.IdentityPublicKey.AsSpan().SequenceEqual(user.IdentityPublicKey))
        {
            return null;
        }

        // Only the groups the last server manifest lists, every epoch of each: the phone refuses any other (context groups
        // are listed only while the owner has context data on).
        var listed = ManifestSigner.Decode(user.Manifest!).Groups.Select(g => g.Group).ToHashSet(StringComparer.Ordinal);
        var seed = keys.IdentityKey.Export(KeyBlobFormat.RawPrivateKey);
        var groups = keys.AllGroupKeys
            .Where(k => listed.Contains(TypeGroupNames.NameOf(k.Key.Group)))
            .Select(k => new HandoffGroupKey(
                TypeGroupNames.NameOf(k.Key.Group),
                k.Key.Epoch,
                k.Value.Export(KeyBlobFormat.RawPrivateKey)))
            .OrderBy(g => g.Group, StringComparer.Ordinal)
            .ThenBy(g => g.GroupEpoch)
            .ToList();
        try
        {
            return KeyHandoff.Seal(recipient, context, seed, groups);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
            groups.ForEach(g => CryptographicOperations.ZeroMemory(g.PrivateKey));
        }
    }
}
