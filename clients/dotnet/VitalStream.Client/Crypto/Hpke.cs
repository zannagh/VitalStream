// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;

namespace VitalStream.Client.Crypto;

/// <summary>RFC 9180 HPKE, base mode, single shot: DHKEM(X25519, HKDF-SHA256), HKDF-SHA256, ChaCha20-Poly1305.</summary>
internal static class Hpke
{
    private static readonly byte[] Kem = [.. "KEM"u8, 0, 0x20];
    private static readonly byte[] Suite = [.. "HPKE"u8, 0, 0x20, 0, 1, 0, 3];

    /// <summary>Opens a message sealed to <paramref name="privateKey"/>; throws when it does not open.</summary>
    public static byte[] Open(byte[] privateKey, byte[] enc, byte[] info, byte[] ciphertext, byte[]? aad = null)
    {
        using var key = ImportPrivate(privateKey);
        var own = key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
        var schedule = Derive(Agree(key, enc), enc, own, info);
        try
        {
            return Primitives.Open(schedule.Key, schedule.BaseNonce, ciphertext, aad ?? []);
        }
        finally
        {
            Forget(schedule);
        }
    }

    /// <summary>Seals to <paramref name="publicKey"/> with a fresh ephemeral key, or the given one in tests.</summary>
    public static (byte[] Enc, byte[] Ciphertext) Seal(
        byte[] publicKey,
        byte[] info,
        byte[] plaintext,
        byte[]? aad = null,
        byte[]? ephemeralPrivateKey = null)
    {
        using var ephemeral = ephemeralPrivateKey is null
            ? Key.Create(KeyAgreementAlgorithm.X25519, Exportable())
            : ImportPrivate(ephemeralPrivateKey);
        var enc = ephemeral.PublicKey.Export(KeyBlobFormat.RawPublicKey);
        var schedule = Derive(Agree(ephemeral, publicKey), enc, publicKey, info);
        try
        {
            return (enc, Primitives.Seal(schedule.Key, schedule.BaseNonce, plaintext, aad ?? []));
        }
        finally
        {
            Forget(schedule);
        }
    }

    /// <summary>The shared secret and the key schedule of base mode, from the Diffie-Hellman result, which it overwrites.</summary>
    internal static (byte[] SharedSecret, byte[] Key, byte[] BaseNonce) Derive(byte[] dh, byte[] enc, byte[] recipientPublic, byte[] info)
    {
        var eae = Extract(Kem, [], "eae_prk", dh);
        var shared = Expand(Kem, eae, "shared_secret", [.. enc, .. recipientPublic], 32);
        byte[] context = [0, .. Extract(Suite, [], "psk_id_hash", []), .. Extract(Suite, [], "info_hash", info)];
        var secret = Extract(Suite, shared, "secret", []);
        var result = (shared, Expand(Suite, secret, "key", context, 32), Expand(Suite, secret, "base_nonce", context, Primitives.NonceLength));
        CryptographicOperations.ZeroMemory(dh);
        CryptographicOperations.ZeroMemory(eae);
        CryptographicOperations.ZeroMemory(secret);
        return result;
    }

    internal static Key ImportPrivate(byte[] privateKey)
    {
        if (privateKey.Length != 32)
        {
            throw new CryptographicException("An X25519 private key has 32 bytes.");
        }

        return Key.Import(KeyAgreementAlgorithm.X25519, privateKey, KeyBlobFormat.RawPrivateKey, Exportable());
    }

    internal static KeyCreationParameters Exportable() => new() { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };

    private static void Forget((byte[] SharedSecret, byte[] Key, byte[] BaseNonce) schedule)
    {
        CryptographicOperations.ZeroMemory(schedule.SharedSecret);
        CryptographicOperations.ZeroMemory(schedule.Key);
    }

    private static byte[] Agree(Key key, byte[] peerPublic)
    {
        if (!PublicKey.TryImport(KeyAgreementAlgorithm.X25519, peerPublic, KeyBlobFormat.RawPublicKey, out var peer) || peer is null)
        {
            throw new CryptographicException("Not an X25519 public key.");
        }

        var parameters = new SharedSecretCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };
        using var agreed = KeyAgreementAlgorithm.X25519.Agree(key, peer, in parameters)
            ?? throw new CryptographicException("The key agreement failed.");
        return agreed.Export(SharedSecretBlobFormat.RawSharedSecret);
    }

    // The labeled input holds the Diffie-Hellman result or a secret: it is overwritten once used.
    private static byte[] Extract(byte[] suite, byte[] salt, string label, byte[] ikm)
    {
        byte[] labeled = [.. "HPKE-v1"u8, .. suite, .. Encoding.ASCII.GetBytes(label), .. ikm];
        try
        {
            return HKDF.Extract(HashAlgorithmName.SHA256, labeled, salt);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(labeled);
        }
    }

    private static byte[] Expand(byte[] suite, byte[] prk, string label, byte[] info, int length) =>
        HKDF.Expand(
            HashAlgorithmName.SHA256,
            prk,
            length,
            [(byte)(length >> 8), (byte)length, .. "HPKE-v1"u8, .. suite, .. Encoding.ASCII.GetBytes(label), .. info]);
}
