// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Hpke;
using VitalStream.Crypto.Payload;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// What a batch must look like before the database is asked anything. Every sample's type must belong to the batch's
/// group, which is the data key's group (the database enforces that second link too), so a sample cannot be filed under
/// a group whose key it was not sealed for. Sizes are those of VS1; a ciphertext is a padded payload plus its tag.
/// </summary>
public static class BatchRules
{
    public const int MaxSamples = 500;

    /// <summary>The ciphertext of a batch together; the phone splits larger ones.</summary>
    public const int MaxCiphertextBytes = 1024 * 1024;

    public const int MaxSampleCiphertext = 64 * 1024;

    public static bool IsWellFormed(BatchUpload batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Samples is not { Count: > 0 and <= MaxSamples } samples || batch.DataKey is null || batch.ContentHash is null
            || batch.KeyEpoch < 1 || batch.GroupEpoch < 1 || batch.Group is null || !Vs1TypeGroups.Groups.Contains(batch.Group)
            || batch.DataKey.HpkeEnc?.Length != Vs1Hpke.EncapsulatedKeySize
            || batch.DataKey.WrappedDek?.Length != DataKeySealer.DataKeySize + Vs1Hpke.TagSize
            || batch.DataKey.CommitTag?.Length != DataKeySealer.DataKeySize)
        {
            return false;
        }

        var total = 0L;
        foreach (var sample in samples)
        {
            if (!IsWellFormedSample(sample, batch.Group))
            {
                return false;
            }

            total += sample.Ciphertext.Length;
        }

        return total <= MaxCiphertextBytes
            && samples.Select(s => s.Uuid).Distinct().Count() == samples.Count
            && CryptographicOperations.FixedTimeEquals(BatchContentHash.Compute(batch), batch.ContentHash);
    }

    private static bool IsWellFormedSample(SampleUpload sample, string group) =>
        sample is { Type: not null, Nonce: not null, Ciphertext: not null }
        && Vs1TypeGroups.TryGetGroup(sample.Type, out var typeGroup) && typeGroup == group
        && sample.EndUs >= sample.StartUs && sample.PayloadVersion >= 1
        && sample.Nonce.Length == SamplePayloadCipher.NonceSize
        && sample.Ciphertext.Length is > SamplePayloadCipher.TagSize and <= MaxSampleCiphertext
        && (sample.Ciphertext.Length - SamplePayloadCipher.TagSize) % SamplePayloadCipher.PaddingBucketSize == 0;
}
