// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Keys;

/// <summary>
/// The user's root key RK: 256 random bits, in plaintext only in server memory. It seals the identity key and the
/// group keys (XChaCha20-Poly1305, stored as <c>nonce || ciphertext || tag</c>) and is itself wrapped under the
/// passphrase and the recovery code.
/// </summary>
public sealed class RootKey : IDisposable
{
    public const int Size = WrapAead.KeySize;

    private const int PrivateKeySize = 32;

    private readonly Key key;

    private RootKey(Key key) => this.key = key;

    public static RootKey Create()
    {
        var exportable = new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };
        return new RootKey(Key.Create(WrapAead.Algorithm, in exportable));
    }

    /// <summary>Seals a private key (Ed25519 for the identity slot, X25519 for a group slot) under this root key.</summary>
    public byte[] SealPrivateKey(Key privateKey, RootSealSlot slot) => SealPrivateKey(privateKey, slot, nonce: null);

    /// <summary>Opens a sealed private key. The result can be exported, so it can be sealed again or wrapped for a credential.</summary>
    /// <exception cref="CryptographicException">The blob does not open under this root key and slot.</exception>
    public Key OpenPrivateKey(RootSealSlot slot, byte[] sealedKey)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(sealedKey);
        if (sealedKey.Length != WrapAead.NonceSize + PrivateKeySize + WrapAead.TagSize)
        {
            throw new CryptographicException(WrapAead.Failed);
        }

        Span<byte> privateKey = stackalloc byte[PrivateKeySize];
        try
        {
            WrapAead.Open(key, slot.ToAad(), sealedKey[..WrapAead.NonceSize], sealedKey[WrapAead.NonceSize..], privateKey);
            var exportable = new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };
            var algorithm = slot.Algorithm ?? throw new CryptographicException(WrapAead.Failed);
            return Key.Import(algorithm, privateKey, KeyBlobFormat.RawPrivateKey, in exportable);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateKey);
        }
    }

    public void Dispose() => key.Dispose();

    public override string ToString() => nameof(RootKey);

    /// <summary>Seals plain key bytes (an access key) into a credential slot; stored as <c>nonce || ciphertext || tag</c>.</summary>
    internal byte[] SealBytes(RootSealSlot slot, ReadOnlySpan<byte> value)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (!slot.IsCredential)
        {
            throw new ArgumentException("Only a credential slot holds plain key bytes.", nameof(slot));
        }

        var (nonce, ciphertext) = WrapAead.Seal(key, slot.ToAad(), value, nonce: null);
        return [.. nonce, .. ciphertext];
    }

    /// <summary>Opens bytes sealed by <see cref="SealBytes"/> into <paramref name="output"/>; the caller zeroes it.</summary>
    /// <exception cref="CryptographicException">The blob does not open under this root key and slot.</exception>
    internal void OpenBytes(RootSealSlot slot, byte[] sealedValue, Span<byte> output)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(sealedValue);
        if (!slot.IsCredential || sealedValue.Length != WrapAead.NonceSize + output.Length + WrapAead.TagSize)
        {
            throw new CryptographicException(WrapAead.Failed);
        }

        WrapAead.Open(key, slot.ToAad(), sealedValue[..WrapAead.NonceSize], sealedValue[WrapAead.NonceSize..], output);
    }

    /// <summary>Imports root key bytes; the caller zeroes its copy.</summary>
    internal static RootKey FromBytes(ReadOnlySpan<byte> value)
    {
        var exportable = new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };
        return new RootKey(Key.Import(WrapAead.Algorithm, value, KeyBlobFormat.RawSymmetricKey, in exportable));
    }

    /// <summary>Copies the key bytes into <paramref name="destination"/> to wrap them; the caller zeroes it.</summary>
    internal void Export(Span<byte> destination)
    {
        if (!key.TryExport(KeyBlobFormat.RawSymmetricKey, destination, out var written) || written != Size)
        {
            throw new CryptographicException("The root key could not be exported.");
        }
    }

    internal byte[] SealPrivateKey(Key privateKey, RootSealSlot slot, byte[]? nonce)
    {
        ArgumentNullException.ThrowIfNull(privateKey);
        ArgumentNullException.ThrowIfNull(slot);
        if (privateKey.Algorithm != slot.Algorithm)
        {
            throw new ArgumentException("The key does not fit the slot.", nameof(privateKey));
        }

        Span<byte> raw = stackalloc byte[PrivateKeySize];
        try
        {
            if (!privateKey.TryExport(KeyBlobFormat.RawPrivateKey, raw, out var written) || written != PrivateKeySize)
            {
                throw new CryptographicException("The private key could not be exported.");
            }

            var (usedNonce, ciphertext) = WrapAead.Seal(key, slot.ToAad(), raw, nonce);
            return [.. usedNonce, .. ciphertext];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }
}
