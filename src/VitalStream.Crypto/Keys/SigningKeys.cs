// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.Keys;

/// <summary>
/// Ed25519 keys of VS1: the per-user identity key (IK), which signs key manifests and is sealed under the root key,
/// and the per-instance queue-signing key (QSK), which is stored beside the pepper as its 32-byte seed. A fingerprint
/// is <c>SHA-256(canon("VS1", "fingerprint", role, public_key))</c> with role <c>ik</c> or <c>qsk</c>, so one key's
/// fingerprint can never pass as the other's.
/// </summary>
public static class SigningKeys
{
    public const string IdentityRole = "ik";

    public const string QueueSigningRole = "qsk";

    /// <summary>An identity key that only a phone holds, so its fingerprint never matches a server-made one.</summary>
    public const string PhoneIdentityRole = "phone-ik";

    /// <summary>The fingerprint role of a browser reader's X25519 key, shown as eight words before the phone approves it.</summary>
    public const string BrowserReaderRole = "browser-reader";

    /// <summary>
    /// The fingerprint role of an API reader's or webhook's receiver key (X25519), shown as eight words on the phone before
    /// it re-approves the key, to compare with the client tool.
    /// </summary>
    public const string ApiReceiverRole = "api-receiver";

    /// <summary>
    /// The fingerprint role of a write client's Ed25519 signing key: its eight words differ from any receiver key's words,
    /// so neither kind of key can stand in for the other.
    /// </summary>
    public const string ApiSignerRole = "api-signer";

    public const int PublicKeySize = 32;

    public const int SeedSize = 32;

    public const int SignatureSize = 64;

    public static readonly SignatureAlgorithm Algorithm = SignatureAlgorithm.Ed25519;

    /// <summary>Creates a key whose seed can be exported, so it can be sealed under the root key or written to the secret store.</summary>
    public static Key Create()
    {
        var exportable = new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };
        return Key.Create(Algorithm, in exportable);
    }

    /// <summary>Loads a key from its seed, such as the QSK from the instance's secret store; the caller zeroes its copy.</summary>
    public static Key FromSeed(ReadOnlySpan<byte> seed)
    {
        if (seed.Length != SeedSize)
        {
            throw new ArgumentException("An Ed25519 seed is 32 bytes.", nameof(seed));
        }

        var exportable = new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };
        return Key.Import(Algorithm, seed, KeyBlobFormat.RawPrivateKey, in exportable);
    }

    /// <summary>Copies the seed out once, to write it to the secret store.</summary>
    public static byte[] ExportSeed(Key key)
    {
        RequireEd25519(key);
        return key.Export(KeyBlobFormat.RawPrivateKey);
    }

    public static byte[] PublicKeyBytes(Key key)
    {
        RequireEd25519(key);
        return key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
    }

    /// <summary>Computes a key's fingerprint for its role, as shown at pairing and pinned by the phone.</summary>
    public static byte[] Fingerprint(string role, ReadOnlySpan<byte> publicKey)
    {
        if (role is not (IdentityRole or QueueSigningRole or PhoneIdentityRole or BrowserReaderRole or ApiReceiverRole or ApiSignerRole)
            || publicKey.Length != PublicKeySize)
        {
            throw new ArgumentException("Unknown role or wrong key size.", nameof(role));
        }

        return SHA256.HashData(new CanonicalWriter().Add(Vs1Suite.Name).Add(Vs1Suite.FingerprintLabel).Add(role).Add(publicKey).ToArray());
    }

    /// <summary>Verifies an Ed25519 signature; false for a malformed key or signature.</summary>
    internal static bool Verify(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature) =>
        signature.Length == SignatureSize
        && PublicKey.TryImport(Algorithm, publicKey, KeyBlobFormat.RawPublicKey, out var key)
        && Algorithm.Verify(key!, message, signature);

    internal static void RequireEd25519(Key key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Algorithm != Algorithm)
        {
            throw new ArgumentException("The key is not an Ed25519 key.", nameof(key));
        }
    }
}
