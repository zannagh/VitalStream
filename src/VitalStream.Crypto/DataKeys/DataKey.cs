// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;

namespace VitalStream.Crypto.DataKeys;

/// <summary>
/// A per-batch data key: a non-exportable ChaCha20-Poly1305 key plus its commitment tag, computed from the key
/// bytes themselves. Sample encryption takes this type only, so the tag bound into a sample's AAD always belongs
/// to the key that seals or opens it.
/// </summary>
public sealed class DataKey : IDisposable
{
    private readonly byte[] commitTag;

    private DataKey(Key key, byte[] tag)
    {
        Key = key;
        commitTag = tag;
    }

    /// <summary>Gets <c>HMAC-SHA256(data key, "VS1/commit")</c>. Not secret; stored as <c>data_keys.commit_tag</c>.</summary>
    public ReadOnlySpan<byte> CommitTag => commitTag;

    internal Key Key { get; }

    public void Dispose() => Key.Dispose();

    /// <summary>Imports raw key bytes; the caller zeroes its copy.</summary>
    internal static DataKey FromBytes(ReadOnlySpan<byte> keyBytes) => new(
        Key.Import(AeadAlgorithm.ChaCha20Poly1305, keyBytes, KeyBlobFormat.RawSymmetricKey),
        KeyCommitment.Compute(keyBytes));
}
