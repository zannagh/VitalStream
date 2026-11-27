// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;

namespace VitalStream.Crypto.DataKeys;

/// <summary>
/// A per-batch data key: a non-exportable ChaCha20-Poly1305 key, the context it was sealed for, and its commitment
/// tag computed from the key bytes themselves. Sample encryption takes this type only, so the group and tag bound
/// into a sample's AAD always belong to the key that seals or opens it.
/// </summary>
public sealed class DataKey : IDisposable
{
    /// <summary>
    /// Most seals one data key instance allows. Nonces are random 96-bit values; at this count the chance of a
    /// repeat stays below 2^-57. A batch holds at most 500 samples.
    /// </summary>
    public const long MaxSeals = 1L << 20;

    private readonly byte[] commitTag;
    private long seals;

    private DataKey(Key key, DataKeyContext context, byte[] tag)
    {
        Key = key;
        Context = context;
        commitTag = tag;
    }

    public DataKeyContext Context { get; }

    /// <summary>Gets the commitment tag. Not secret; stored as <c>data_keys.commit_tag</c>.</summary>
    public ReadOnlySpan<byte> CommitTag => commitTag;

    internal Key Key { get; }

    public void Dispose() => Key.Dispose();

    public override string ToString() => nameof(DataKey);

    /// <summary>Imports raw key bytes; the caller zeroes its copy.</summary>
    internal static DataKey FromBytes(ReadOnlySpan<byte> keyBytes, DataKeyContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new DataKey(
            Key.Import(AeadAlgorithm.ChaCha20Poly1305, keyBytes, KeyBlobFormat.RawSymmetricKey),
            context,
            KeyCommitment.Compute(keyBytes));
    }

    /// <summary>Counts one seal and refuses once <see cref="MaxSeals"/> is reached.</summary>
    internal void CountSeal()
    {
        if (Interlocked.Increment(ref seals) > MaxSeals)
        {
            throw new CryptographicException("The data key reached its seal limit.");
        }
    }
}
