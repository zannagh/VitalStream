// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Client.Records;

namespace VitalStream.Client.Crypto;

/// <summary>Opens one sealed sample payload with its data key.</summary>
internal static class SamplePayload
{
    /// <summary>The unpadded payload, or null when it does not verify or claims a type of another group.</summary>
    public static byte[]? Open(OpenedDataKey key, Guid userId, SealedRecord record)
    {
        if (record is not { Type: not null, Group: not null, StartUs: { } start, EndUs: { } end, SourceId: { } source, PayloadVersion: { } version, Nonce: { } nonce, Ciphertext: { } ciphertext }
            || !string.Equals(record.Group, key.Group, StringComparison.Ordinal)
            || TypeGroups.Contradicts(record.Type, key.Group))
        {
            return null;
        }

        var aad = Canon.Encode("VS1", "sample", userId, key.Group, record.Uuid, record.Type, start, end, source, (long)version, key.CommitTag);
        byte[] padded;
        try
        {
            padded = Primitives.Open(key.Key, nonce, ciphertext, aad);
        }
        catch (CryptographicException)
        {
            return null;
        }

        var payload = Padding.Remove(padded);
        CryptographicOperations.ZeroMemory(padded);
        return payload;
    }
}
