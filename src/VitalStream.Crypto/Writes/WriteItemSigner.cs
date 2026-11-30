// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Writes;

/// <summary>
/// Signs write-queue items with the instance's queue-signing key:
/// <c>Ed25519(qsk, canon("VS1", "write-item", write_id, user_id, device_id, credential_id, op, type, tier, confirmation,
/// payload_hash, expires_at_ms))</c>. The phone checks the signature against the key it pinned at pairing, so a row
/// someone wrote into the database without the key is refused, and so is a signed item whose tier, confirmation, type,
/// device or payload was changed. The payload hash is over the sealed bytes, never over the plaintext.
/// </summary>
public static class WriteItemSigner
{
    public const string Create = "create";

    public const string Delete = "delete";

    public const string Standard = "standard";

    public const string Restricted = "restricted";

    public const string Auto = "auto";

    public const string FirstUse = "first_use";

    public const string Every = "every";

    public const int PayloadHashSize = 32;

    public static byte[] Sign(Key queueSigningKey, WriteItem item)
    {
        SigningKeys.RequireEd25519(queueSigningKey);
        return SigningKeys.Algorithm.Sign(queueSigningKey, Message(item));
    }

    /// <summary>True when <paramref name="signature"/> is the key's signature over exactly <paramref name="item"/>.</summary>
    public static bool Verify(ReadOnlySpan<byte> queueSigningPublicKey, WriteItem item, ReadOnlySpan<byte> signature) =>
        SigningKeys.Verify(queueSigningPublicKey, Message(item), signature);

    /// <summary>The payload hash: SHA-256 over the encapsulated key followed by the ciphertext.</summary>
    public static byte[] PayloadHash(ReadOnlySpan<byte> encapsulatedKey, ReadOnlySpan<byte> ciphertext)
    {
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(encapsulatedKey);
        hash.AppendData(ciphertext);
        return hash.GetHashAndReset();
    }

    internal static byte[] Message(WriteItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Operation is not (Create or Delete)
            || item.Tier is not (Standard or Restricted)
            || item.Confirmation is not (Auto or FirstUse or Every)
            || item.PayloadHash is not { Length: PayloadHashSize }
            || string.IsNullOrEmpty(item.Type))
        {
            throw new ArgumentException("The item has an unknown operation, tier or confirmation, or a malformed hash.", nameof(item));
        }

        return new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.WriteItemLabel)
            .Add(item.WriteId)
            .Add(item.UserId)
            .Add(item.DeviceId)
            .Add(item.CredentialId)
            .AddAscii(item.Operation)
            .AddAscii(item.Type)
            .AddAscii(item.Tier)
            .AddAscii(item.Confirmation)
            .Add(item.PayloadHash)
            .Add(item.ExpiresAtMs)
            .ToArray();
    }
}
