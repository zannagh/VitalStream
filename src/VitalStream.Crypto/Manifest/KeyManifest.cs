// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.Manifest;

/// <summary>
/// A user's key manifest, signed by the identity key. Body = <c>canon("VS1", "manifest", user_id, key_epoch, counter,
/// ik_public, qsk_public, groups, prev_ik_public, prev_ik_sig, for_cause)</c>, where <c>groups</c> is the nested
/// <c>canon(group, group_epoch, public_key, …)</c> in ordinal order of the group names, the two <c>prev</c> fields are
/// both empty unless the identity key was rotated into this key epoch, and <c>for_cause</c> is the int64 1 for a
/// rotation because a key may have leaked, otherwise 0. Every public key must pass <see cref="PublicKeyRules"/>, and
/// the queue-signing key must differ from the identity keys.
/// </summary>
/// <param name="UserId">Owner of the keys.</param>
/// <param name="KeyEpoch">The user's key epoch; changes only together with the identity key.</param>
/// <param name="Counter">Increases with every new manifest, across key epochs.</param>
/// <param name="IdentityPublicKey">Ed25519 public key that signs this manifest.</param>
/// <param name="QueueSigningPublicKey">Ed25519 public key the phone checks write-queue items against.</param>
/// <param name="Groups">The current key of each group, sorted by group name (ordinal).</param>
/// <param name="PreviousIdentityPublicKey">The identity key of the previous key epoch, if it cross-signed this one.</param>
/// <param name="PreviousIdentitySignature">That key's signature from <see cref="ManifestSigner.CrossSign"/>.</param>
/// <param name="ForCause">
/// True when the rotation happened because a key may have leaked. Phones then ask their owner instead of following
/// the cross-signature on their own. Only allowed together with a cross-signature.
/// </param>
public sealed record KeyManifest(
    Guid UserId,
    long KeyEpoch,
    long Counter,
    byte[] IdentityPublicKey,
    byte[] QueueSigningPublicKey,
    IReadOnlyList<ManifestGroupKey> Groups,
    byte[]? PreviousIdentityPublicKey = null,
    byte[]? PreviousIdentitySignature = null,
    bool ForCause = false)
{
    private const string Invalid = "The key manifest is invalid.";

    public override string ToString() => nameof(KeyManifest);

    /// <summary>Checks sizes, ranges, keys and group order; the same rules apply when signing and when parsing.</summary>
    /// <exception cref="CryptographicException">A rule is broken.</exception>
    internal void Validate()
    {
        var hasPrevious = PreviousIdentityPublicKey is not null;
        if (KeyEpoch < 1 || Counter < 1
            || !PublicKeyRules.IsAcceptableEd25519(IdentityPublicKey)
            || !PublicKeyRules.IsAcceptableEd25519(QueueSigningPublicKey)
            || QueueSigningPublicKey.AsSpan().SequenceEqual(IdentityPublicKey)
            || Groups is null
            || hasPrevious != (PreviousIdentitySignature is not null)
            || (ForCause && !hasPrevious)
            || (hasPrevious && !IsValidPrevious()))
        {
            throw new CryptographicException(Invalid);
        }

        ValidateGroups();
    }

    internal byte[] ToBody()
    {
        Validate();
        var groups = new CanonicalWriter();
        foreach (var group in Groups)
        {
            groups.AddAscii(group.Group).Add(group.GroupEpoch).Add(group.PublicKey);
        }

        return new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.ManifestLabel)
            .Add(UserId)
            .Add(KeyEpoch)
            .Add(Counter)
            .Add(IdentityPublicKey)
            .Add(QueueSigningPublicKey)
            .Add(groups.ToArray())
            .Add(PreviousIdentityPublicKey ?? [])
            .Add(PreviousIdentitySignature ?? [])
            .Add(ForCause ? 1L : 0L)
            .ToArray();
    }

    private bool IsValidPrevious() =>
        PublicKeyRules.IsAcceptableEd25519(PreviousIdentityPublicKey)
        && PreviousIdentitySignature!.Length == SigningKeys.SignatureSize
        && !PreviousIdentityPublicKey.AsSpan().SequenceEqual(IdentityPublicKey)
        && !PreviousIdentityPublicKey.AsSpan().SequenceEqual(QueueSigningPublicKey);

    private void ValidateGroups()
    {
        string? previousGroup = null;
        foreach (var group in Groups)
        {
            if (group?.Group is null || !Vs1TypeGroups.Groups.Contains(group.Group)
                || (previousGroup is not null && string.CompareOrdinal(previousGroup, group.Group) >= 0)
                || group.GroupEpoch < 1 || !PublicKeyRules.IsAcceptableX25519(group.PublicKey))
            {
                throw new CryptographicException(Invalid);
            }

            previousGroup = group.Group;
        }
    }
}
