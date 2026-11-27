// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Manifest;

/// <summary>
/// Signs key manifests with the identity key, and cross-signs a new identity key with the old one when the keys are
/// rotated or recovered. A reset has no old identity key, so its first manifest carries no cross-signature.
/// </summary>
public static class ManifestSigner
{
    /// <summary>Signs a manifest; returns the bytes to store in <c>users.manifest</c> and serve to phones.</summary>
    /// <exception cref="ArgumentException">The key is not the manifest's identity key.</exception>
    public static byte[] Sign(KeyManifest manifest, Key identityKey)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (!SigningKeys.PublicKeyBytes(identityKey).AsSpan().SequenceEqual(manifest.IdentityPublicKey))
        {
            throw new ArgumentException("The key is not the manifest's identity key.", nameof(identityKey));
        }

        var body = manifest.ToBody();
        return SignedManifest.Encode(body, SigningKeys.Algorithm.Sign(identityKey, body));
    }

    /// <summary>
    /// Signs <c>canon("VS1", "ik-rotate", user_id, old_ik_public, new_ik_public, key_epoch)</c> with the old identity
    /// key. The result goes into every manifest of the new key epoch as <c>prev_ik_sig</c>, so a phone that missed the
    /// first one still follows the change.
    /// </summary>
    public static byte[] CrossSign(Key oldIdentityKey, Guid userId, byte[] newIdentityPublicKey, long keyEpoch)
    {
        var message = RotationMessage(userId, SigningKeys.PublicKeyBytes(oldIdentityKey), newIdentityPublicKey, keyEpoch);
        return SigningKeys.Algorithm.Sign(oldIdentityKey, message);
    }

    internal static byte[] RotationMessage(Guid userId, ReadOnlySpan<byte> oldIdentity, ReadOnlySpan<byte> newIdentity, long keyEpoch) =>
        new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.IdentityRotationLabel)
            .Add(userId)
            .Add(oldIdentity)
            .Add(newIdentity)
            .Add(keyEpoch)
            .ToArray();
}
