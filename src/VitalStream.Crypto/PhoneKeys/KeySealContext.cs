// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// The one slot a key seal opens in. It fixes the length of the sealing secret and which public key the content must
/// have, so neither can be passed in separately.
/// </summary>
internal sealed class KeySealContext
{
    public const string IdentityTarget = "identity";

    private readonly byte[] publicKey;

    private readonly Algorithm? algorithm;

    private KeySealContext(byte[] encoded, int secretSize, byte[] publicKey, Algorithm? algorithm)
    {
        Encoded = encoded;
        SecretSize = secretSize;
        this.publicKey = publicKey.ToArray();
        this.algorithm = algorithm;
    }

    public byte[] Encoded { get; }

    /// <summary>Gets the length of the sealing secret: a root key or a recovery code.</summary>
    public int SecretSize { get; }

    /// <summary>A private key under the root key; target is <see cref="IdentityTarget"/> (group epoch 0) or a group name.</summary>
    public static KeySealContext Key(Guid userId, long keyEpoch, string target, long groupEpoch, byte[] publicKey)
    {
        var valid = target == IdentityTarget ? groupEpoch == 0 : Vs1TypeGroups.Groups.Contains(target) && groupEpoch >= 1;
        if (!valid || keyEpoch < 1 || publicKey.Length != SigningKeys.PublicKeySize)
        {
            throw new ArgumentException("Not a key slot.", nameof(target));
        }

        var encoded = new CanonicalWriter()
            .Add(Vs1Suite.Name).Add(Vs1Suite.KeySealLabel).Add(PhoneManifest.Version)
            .Add(userId).Add(keyEpoch).AddAscii(target).Add(groupEpoch).Add(publicKey)
            .ToArray();
        Algorithm algorithm = target == IdentityTarget ? SigningKeys.Algorithm : KeyAgreementAlgorithm.X25519;
        return new KeySealContext(encoded, RootKey.Size, publicKey, algorithm);
    }

    /// <summary>The root key under the recovery code. A root key has no public key: the identity key it opens proves it.</summary>
    public static KeySealContext Recovery(Guid userId, Guid recoveryId, long keyEpoch, byte[] identityPublicKey)
    {
        if (keyEpoch < 1 || identityPublicKey.Length != SigningKeys.PublicKeySize)
        {
            throw new ArgumentException("Not a recovery slot.", nameof(keyEpoch));
        }

        var encoded = new CanonicalWriter()
            .Add(Vs1Suite.Name).Add(Vs1Suite.RecoverySealLabel).Add(PhoneManifest.Version)
            .Add(userId).Add(recoveryId).Add(keyEpoch).Add(identityPublicKey)
            .ToArray();
        return new KeySealContext(encoded, Wraps.RecoveryCode.Size, identityPublicKey, null);
    }

    /// <summary>True when the content belongs here: for a key slot, when it is the private half of the slot's public key.</summary>
    public bool Fits(ReadOnlySpan<byte> content)
    {
        if (algorithm is null)
        {
            return content.Length == RootKey.Size;
        }

        if (!NSec.Cryptography.Key.TryImport(algorithm, content, KeyBlobFormat.RawPrivateKey, out var key))
        {
            return false;
        }

        using (key)
        {
            return CryptographicOperations.FixedTimeEquals(key!.PublicKey.Export(KeyBlobFormat.RawPublicKey), publicKey);
        }
    }

    public override string ToString() => nameof(KeySealContext);
}
