// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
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
    /// <summary>
    /// Signs a manifest; returns the signed bytes (the server no longer stores or serves one; phones sign their own). A
    /// cross-signature in the manifest is checked first, so the server never publishes a chain that phones would refuse.
    /// </summary>
    /// <exception cref="ArgumentException">The key is not the manifest's identity key.</exception>
    /// <exception cref="CryptographicException">The manifest breaks a rule or its cross-signature is invalid.</exception>
    public static byte[] Sign(KeyManifest manifest, Key identityKey)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (!SigningKeys.PublicKeyBytes(identityKey).AsSpan().SequenceEqual(manifest.IdentityPublicKey))
        {
            throw new ArgumentException("The key is not the manifest's identity key.", nameof(identityKey));
        }

        var body = manifest.ToBody();
        if (!HasValidCrossSignature(manifest))
        {
            throw new CryptographicException("The cross-signature is invalid.");
        }

        return SignedManifest.Encode(body, SigningKeys.Algorithm.Sign(identityKey, body));
    }

    /// <summary>
    /// Signs <c>canon("VS1", "ik-rotate", user_id, old_ik_public, new_ik_public, key_epoch, for_cause)</c> with the old
    /// identity key. The result goes into every manifest of the new key epoch as <c>prev_ik_sig</c>, so a phone that
    /// missed the first one still follows the change.
    /// </summary>
    public static byte[] CrossSign(Key oldIdentityKey, Guid userId, byte[] newIdentityPublicKey, long keyEpoch, bool forCause)
    {
        var message = RotationMessage(userId, SigningKeys.PublicKeyBytes(oldIdentityKey), newIdentityPublicKey, keyEpoch, forCause);
        return SigningKeys.Algorithm.Sign(oldIdentityKey, message);
    }

    /// <summary>
    /// Gets the counter of the next manifest: <c>max(stored + 1, unix milliseconds now)</c>. A counter that follows the
    /// clock stays above every value phones have pinned even after the database was restored from an older backup;
    /// in milliseconds, even a burst of manifests only runs it ahead of the clock by that many milliseconds, so a
    /// restore soon after such a burst still lands above them.
    /// </summary>
    public static long NextCounter(long storedCounter, DateTimeOffset now) =>
        Math.Max(checked(storedCounter + 1), now.ToUnixTimeMilliseconds());

    /// <summary>
    /// Reads a manifest this server stored, checking its encoding and rules but not its signature. Only for a server
    /// manifest it signed before phone keys (to see which keys it lists); phones and clients use
    /// <see cref="ManifestVerifier"/>.
    /// </summary>
    /// <exception cref="CryptographicException">The bytes are not a well-formed signed manifest.</exception>
    public static KeyManifest Decode(byte[] signedManifest)
    {
        ArgumentNullException.ThrowIfNull(signedManifest);
        return SignedManifest.Parse(signedManifest).Manifest;
    }

    internal static bool HasValidCrossSignature(KeyManifest manifest) =>
        manifest.PreviousIdentityPublicKey is null
        || SigningKeys.Verify(
            manifest.PreviousIdentityPublicKey,
            RotationMessage(manifest.UserId, manifest.PreviousIdentityPublicKey, manifest.IdentityPublicKey, manifest.KeyEpoch, manifest.ForCause),
            manifest.PreviousIdentitySignature);

    internal static byte[] RotationMessage(Guid userId, ReadOnlySpan<byte> oldIdentity, ReadOnlySpan<byte> newIdentity, long keyEpoch, bool forCause) =>
        new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.IdentityRotationLabel)
            .Add(userId)
            .Add(oldIdentity)
            .Add(newIdentity)
            .Add(keyEpoch)
            .Add(forCause ? 1L : 0L)
            .ToArray();
}
