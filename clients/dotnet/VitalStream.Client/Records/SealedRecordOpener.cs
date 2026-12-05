// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Crypto;

namespace VitalStream.Client.Records;

/// <summary>Opens sealed records, from an API page or a webhook message, with your private key.</summary>
public sealed class SealedRecordOpener(ReceiverKey key)
{
    /// <summary>Opens every record. One that does not verify comes back as <see cref="RecordStatus.Refused"/>.</summary>
    /// <exception cref="System.Security.Cryptography.CryptographicException">The private key opens none of the group keys.</exception>
    public IReadOnlyList<OpenedRecord> Open(SealedKeys? keys, IReadOnlyList<SealedRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var ring = keys is null ? null : KeyRing.Open(keys, key.PrivateKeyBytes);
        return [.. records.Select(record => OpenOne(ring, record))];
    }

    private static OpenedRecord OpenOne(KeyRing? ring, SealedRecord record)
    {
        if (record.IsDeleted)
        {
            return new OpenedRecord(record, RecordStatus.Deleted, null);
        }

        if (record.Ciphertext is null)
        {
            return new OpenedRecord(record, RecordStatus.Unavailable, null);
        }

        if (ring is null || record.DataKeyId is not { } id || !ring.TryGet(id, out var dataKey))
        {
            return new OpenedRecord(record, RecordStatus.Refused, null);
        }

        var payload = SamplePayload.Open(dataKey, ring.UserId, record);
        return new OpenedRecord(record, payload is null ? RecordStatus.Refused : RecordStatus.Opened, payload);
    }
}
