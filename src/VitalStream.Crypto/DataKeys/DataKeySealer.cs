// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Hpke;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.DataKeys;

/// <summary>
/// Creates per-batch data keys, seals them to a group's X25519 key with HPKE and opens them again. A data key is
/// only handed out after its commitment tag matched.
/// </summary>
public static class DataKeySealer
{
    public const int DataKeySize = 32;

    /// <summary>The size of a sealed data key's commitment tag.</summary>
    public const int CommitTagSize = KeyCommitment.TagSize;

    private const string OpenFailed = "The data key could not be opened.";

    /// <summary>Creates a random data key and seals it to <paramref name="groupKey"/>.</summary>
    public static (DataKey DataKey, SealedDataKey Sealed) Create(PublicKey groupKey, DataKeyContext context)
    {
        RequireKnownGroup(context);
        Span<byte> dataKey = stackalloc byte[DataKeySize];
        RandomNumberGenerator.Fill(dataKey);
        try
        {
            var sealedKey = Seal(groupKey, context, dataKey, ephemeral: null);
            return (DataKey.FromBytes(dataKey, context), sealedKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    /// <summary>Opens a sealed data key and checks its commitment tag.</summary>
    /// <exception cref="CryptographicException">The sealed key does not open under this group key and context, or its commitment tag does not match.</exception>
    public static DataKey Open(Key groupKey, DataKeyContext context, SealedDataKey sealedKey)
    {
        ArgumentNullException.ThrowIfNull(groupKey);
        ArgumentNullException.ThrowIfNull(sealedKey);
        ArgumentNullException.ThrowIfNull(sealedKey.EncapsulatedKey);
        ArgumentNullException.ThrowIfNull(sealedKey.WrappedKey);
        ArgumentNullException.ThrowIfNull(sealedKey.CommitTag);
        RequireKnownGroup(context);
        if (sealedKey.WrappedKey.Length != DataKeySize + Vs1Hpke.TagSize || sealedKey.CommitTag.Length != KeyCommitment.TagSize)
        {
            throw new CryptographicException(OpenFailed);
        }

        Span<byte> dataKey = stackalloc byte[DataKeySize];
        try
        {
            Vs1Hpke.Open(groupKey, sealedKey.EncapsulatedKey, context.ToHpkeInfo(), [], sealedKey.WrappedKey, dataKey);
            if (!KeyCommitment.Verify(dataKey, sealedKey.CommitTag))
            {
                throw new CryptographicException(OpenFailed);
            }

            return DataKey.FromBytes(dataKey, context);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    /// <summary>Seals given key bytes; a null <paramref name="ephemeral"/> draws a fresh one. Test vectors pass their own.</summary>
    internal static SealedDataKey Seal(PublicKey groupKey, DataKeyContext context, ReadOnlySpan<byte> dataKey, Key? ephemeral)
    {
        RequireKnownGroup(context);
        var info = context.ToHpkeInfo();
        var sealedBox = ephemeral is null
            ? Vs1Hpke.Seal(groupKey, info, [], dataKey)
            : Vs1Hpke.Seal(groupKey, info, [], dataKey, ephemeral);
        return new SealedDataKey(sealedBox.EncapsulatedKey, sealedBox.Ciphertext, KeyCommitment.Compute(dataKey));
    }

    private static void RequireKnownGroup(DataKeyContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Group is null || !Vs1TypeGroups.Groups.Contains(context.Group))
        {
            throw new ArgumentException("The data key context names an unknown group.", nameof(context));
        }
    }
}
