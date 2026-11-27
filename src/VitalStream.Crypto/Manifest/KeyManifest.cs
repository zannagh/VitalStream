// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.Manifest;

/// <summary>
/// A user's key manifest, signed by the identity key. Body = <c>canon("VS1", "manifest", user_id, key_epoch, counter,
/// ik_public, qsk_public, groups, prev_ik_public, prev_ik_sig)</c>, where <c>groups</c> is the nested
/// <c>canon(group, group_epoch, public_key, …)</c> in ordinal order of the group names, and the last two fields are
/// both empty unless the identity key was rotated into this key epoch.
/// </summary>
/// <param name="UserId">Owner of the keys.</param>
/// <param name="KeyEpoch">The user's key epoch; changes only together with the identity key.</param>
/// <param name="Counter">Increases with every new manifest, across key epochs.</param>
/// <param name="IdentityPublicKey">Ed25519 public key that signs this manifest.</param>
/// <param name="QueueSigningPublicKey">Ed25519 public key the phone checks write-queue items against.</param>
/// <param name="Groups">The current key of each group, sorted by group name (ordinal).</param>
/// <param name="PreviousIdentityPublicKey">The identity key of the previous key epoch, if it cross-signed this one.</param>
/// <param name="PreviousIdentitySignature">That key's signature from <see cref="ManifestSigner.CrossSign"/>.</param>
public sealed record KeyManifest(
    Guid UserId,
    long KeyEpoch,
    long Counter,
    byte[] IdentityPublicKey,
    byte[] QueueSigningPublicKey,
    IReadOnlyList<ManifestGroupKey> Groups,
    byte[]? PreviousIdentityPublicKey = null,
    byte[]? PreviousIdentitySignature = null)
{
    private const string Invalid = "The key manifest is invalid.";

    public override string ToString() => nameof(KeyManifest);

    /// <summary>Checks sizes, ranges and group order; the same rules apply when signing and when parsing.</summary>
    /// <exception cref="CryptographicException">A rule is broken.</exception>
    internal void Validate()
    {
        var hasPrevious = PreviousIdentityPublicKey is not null;
        if (KeyEpoch < 1 || Counter < 1
            || IdentityPublicKey?.Length != SigningKeys.PublicKeySize
            || QueueSigningPublicKey?.Length != SigningKeys.PublicKeySize
            || Groups is null
            || hasPrevious != (PreviousIdentitySignature is not null)
            || (hasPrevious && (PreviousIdentityPublicKey!.Length != SigningKeys.PublicKeySize
                || PreviousIdentitySignature!.Length != SigningKeys.SignatureSize
                || PreviousIdentityPublicKey.AsSpan().SequenceEqual(IdentityPublicKey))))
        {
            throw new CryptographicException(Invalid);
        }

        string? previousGroup = null;
        foreach (var group in Groups)
        {
            if (group?.Group is null || !Vs1TypeGroups.Groups.Contains(group.Group)
                || (previousGroup is not null && string.CompareOrdinal(previousGroup, group.Group) >= 0)
                || group.GroupEpoch < 1 || group.PublicKey?.Length != SigningKeys.PublicKeySize)
            {
                throw new CryptographicException(Invalid);
            }

            previousGroup = group.Group;
        }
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
            .ToArray();
    }
}
