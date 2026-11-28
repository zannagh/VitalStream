// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// The content hash of a batch, which the phone computes the same way:
/// <c>SHA-256(canon("VS1", "batch", batch_id, key_epoch, group, group_epoch, hpke_enc, wrapped_dek, commit_tag, sample…))</c>,
/// each sample being the fields <c>uuid, type, start_us, end_us, source_id, payload_version, nonce, ciphertext</c> in
/// upload order, integers as int64. A retry with the same batch id must have the same hash.
/// </summary>
public static class BatchContentHash
{
    public static byte[] Compute(BatchUpload batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var writer = new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.BatchLabel)
            .Add(batch.BatchId)
            .Add(batch.KeyEpoch)
            .AddAscii(batch.Group)
            .Add(batch.GroupEpoch)
            .Add(batch.DataKey.HpkeEnc)
            .Add(batch.DataKey.WrappedDek)
            .Add(batch.DataKey.CommitTag);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(writer.ToArray());
        foreach (var s in batch.Samples)
        {
            hash.AppendData(new CanonicalWriter()
                .Add(s.Uuid).AddAscii(s.Type).Add(s.StartUs).Add(s.EndUs).Add(s.SourceId).Add((long)s.PayloadVersion).Add(s.Nonce).Add(s.Ciphertext)
                .ToArray());
        }

        return hash.GetHashAndReset();
    }
}
