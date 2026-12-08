// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// Checks the seals the phone sends with its change 2, which the server keeps for a phone that has to recover: each one
/// 80 bytes, one per target and group epoch; the identity key and every group key the manifest lists among them, with the
/// manifest's public keys; and one recovery seal naming the manifest's identity key, with the code's 32-byte verifier. The
/// server cannot open any of them; this only keeps it from storing what can never match the manifest.
/// </summary>
public static class PhoneMoveSeals
{
    public const int MaxSeals = 1024;

    /// <summary>The length of a sealed key: salt, key and tag.</summary>
    public const int SealedSize = 80;

    private const string Identity = "identity";

    /// <summary>The rows to store, or null when the seals do not fit the manifest.</summary>
    public static IReadOnlyList<PhoneKeySealRow>? Rows(
        Guid userId,
        PhoneManifest manifest,
        IReadOnlyList<MoveSeal>? seals,
        MoveRecovery? recovery)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (seals is null or { Count: 0 or > MaxSeals } || recovery is not { Sealed.Length: SealedSize, Verifier.Length: 32 }
            || recovery.RecoveryId == Guid.Empty || !seals.All(IsWellFormed))
        {
            return null;
        }

        var byTarget = seals.GroupBy(s => (s.Target!, s.GroupEpoch)).ToDictionary(g => g.Key, g => g.ToList());
        var complete = byTarget.Values.All(g => g.Count == 1)
            && Matches(byTarget, (Identity, 0), manifest.IdentityPublicKey)
            && manifest.Groups.All(g => Matches(byTarget, (g.Group, g.GroupEpoch), g.PublicKey));
        if (!complete)
        {
            return null;
        }

        var rows = seals.Select(s => Row(userId, manifest.KeyEpoch, s.Target!, s.GroupEpoch, s.PublicKey!, s.Sealed!)).ToList();
        var recoveryRow = Row(userId, manifest.KeyEpoch, "recovery", 0, manifest.IdentityPublicKey, recovery.Sealed!);
        recoveryRow.IsRecovery = true;
        recoveryRow.RecoveryId = recovery.RecoveryId;
        recoveryRow.Verifier = recovery.Verifier;
        rows.Add(recoveryRow);
        return rows;
    }

    /// <summary>The keys <paramref name="pin"/> names, as a manifest for <see cref="Rows"/>.</summary>
    public static PhoneManifest KeysOf(PhoneManifestPin pin)
    {
        ArgumentNullException.ThrowIfNull(pin);
        return new(
            pin.UserId, pin.KeyEpoch, pin.Counter, pin.SignedAtMs, [], KeyChange.RotationForCause, pin.IdentityPublicKey, [], [],
            pin.Phone.PhoneId, [pin.Phone], pin.Listed, []);
    }

    private static bool IsWellFormed(MoveSeal seal) =>
        seal is { Target: not null, PublicKey.Length: 32, Sealed.Length: SealedSize }
        && (seal.Target == Identity ? seal.GroupEpoch == 0 : TypeGroupNames.TryParse(seal.Target, out _) && seal.GroupEpoch >= 1);

    private static bool Matches(
        Dictionary<(string Target, long GroupEpoch), List<MoveSeal>> seals,
        (string Target, long GroupEpoch) key,
        byte[] publicKey) =>
        seals.TryGetValue(key, out var found) && found[0].PublicKey.AsSpan().SequenceEqual(publicKey);

    private static PhoneKeySealRow Row(
        Guid userId,
        long keyEpoch,
        string target,
        long groupEpoch,
        byte[] publicKey,
        byte[] sealedKey) => new()
    {
        UserId = userId,
        Id = Guid.NewGuid(),
        KeyEpoch = keyEpoch,
        Target = target,
        GroupEpoch = groupEpoch,
        PublicKey = publicKey,
        Sealed = sealedKey,
    };
}
