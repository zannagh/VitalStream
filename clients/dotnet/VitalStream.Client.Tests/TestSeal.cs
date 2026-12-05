// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Crypto;
using VitalStream.Client.Records;

namespace VitalStream.Client.Tests;

/// <summary>Seals made-up records the way the phone does, for cases the vectors do not hold.</summary>
internal static class TestSeal
{
    public static SealedRecord Record(OpenedDataKey key, Guid userId, string type, byte[] payload)
    {
        var record = new SealedRecord("stored", 1, Guid.NewGuid(), type, key.Group, 0, 500, Guid.NewGuid(), 1, key.Id, new byte[12]);
        var padded = new byte[((payload.Length / Padding.Bucket) + 1) * Padding.Bucket];
        payload.CopyTo(padded, 0);
        padded[payload.Length] = 0x80;
        var aad = Canon.Encode("VS1", "sample", userId, key.Group, record.Uuid, type, 0L, 500L, record.SourceId!.Value, 1L, key.CommitTag);
        return record with { Ciphertext = Primitives.Seal(key.Key, record.Nonce, padded, aad) };
    }
}
