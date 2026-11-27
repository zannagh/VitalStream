// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Binary;
using System.Security.Cryptography;
using NSec.Cryptography;

namespace VitalStream.Crypto.Hpke;

/// <summary>An RFC 9180 base-mode encryption context: the AEAD key, base nonce and sequence number (§5.2).</summary>
internal sealed class HpkeContext : IDisposable
{
    public const int NonceSize = 12;

    private const byte ModeBase = 0x00;

    private static readonly AeadAlgorithm Aead = AeadAlgorithm.ChaCha20Poly1305;

    private readonly Key key;
    private readonly byte[] baseNonce;
    private ulong sequence;

    private HpkeContext(Key aeadKey, byte[] aeadBaseNonce)
    {
        key = aeadKey;
        baseNonce = aeadBaseNonce;
    }

    public static HpkeContext FromSharedSecret(ReadOnlySpan<byte> sharedSecret, ReadOnlySpan<byte> info)
    {
        Span<byte> keyBytes = stackalloc byte[HpkeKdf.HashSize];
        var baseNonce = new byte[NonceSize];
        try
        {
            KeySchedule(sharedSecret, info, keyBytes, baseNonce);
            return new HpkeContext(Key.Import(Aead, keyBytes, KeyBlobFormat.RawSymmetricKey), baseNonce);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBytes);
        }
    }

    public byte[] Seal(ReadOnlySpan<byte> aad, ReadOnlySpan<byte> plaintext)
    {
        Span<byte> nonce = stackalloc byte[NonceSize];
        ComputeNonce(nonce);
        var ciphertext = Aead.Encrypt(key, nonce, aad, plaintext);
        IncrementSequence();
        return ciphertext;
    }

    public bool Open(ReadOnlySpan<byte> aad, ReadOnlySpan<byte> ciphertext, Span<byte> plaintext)
    {
        Span<byte> nonce = stackalloc byte[NonceSize];
        ComputeNonce(nonce);
        if (!Aead.Decrypt(key, nonce, aad, ciphertext, plaintext))
        {
            return false;
        }

        IncrementSequence();
        return true;
    }

    public void Dispose()
    {
        key.Dispose();
        CryptographicOperations.ZeroMemory(baseNonce);
    }

    /// <summary>RFC 9180 §5.1 <c>KeySchedule</c> for mode_base with no PSK.</summary>
    internal static void KeySchedule(ReadOnlySpan<byte> sharedSecret, ReadOnlySpan<byte> info, Span<byte> key, Span<byte> baseNonce)
    {
        var suite = HpkeKdf.HpkeSuiteId;
        Span<byte> context = stackalloc byte[1 + (2 * HpkeKdf.HashSize)];
        context[0] = ModeBase;
        HpkeKdf.LabeledExtract(suite, [], "psk_id_hash"u8, [], context.Slice(1, HpkeKdf.HashSize));
        HpkeKdf.LabeledExtract(suite, [], "info_hash"u8, info, context.Slice(1 + HpkeKdf.HashSize, HpkeKdf.HashSize));

        Span<byte> secret = stackalloc byte[HpkeKdf.HashSize];
        try
        {
            HpkeKdf.LabeledExtract(suite, sharedSecret, "secret"u8, [], secret);
            HpkeKdf.LabeledExpand(suite, secret, "key"u8, context, key);
            HpkeKdf.LabeledExpand(suite, secret, "base_nonce"u8, context, baseNonce);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    private void ComputeNonce(Span<byte> nonce)
    {
        baseNonce.CopyTo(nonce);
        Span<byte> counter = stackalloc byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64BigEndian(counter, sequence);
        for (var i = 0; i < counter.Length; i++)
        {
            nonce[NonceSize - counter.Length + i] ^= counter[i];
        }
    }

    private void IncrementSequence()
    {
        if (sequence == ulong.MaxValue)
        {
            throw new CryptographicException("The HPKE message limit is reached.");
        }

        sequence++;
    }
}
