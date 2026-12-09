// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using Microsoft.EntityFrameworkCore;
using NSec.Cryptography;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Data;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Payload;
using VitalStream.Web.Tests.Identity;
using DataKey = VitalStream.Crypto.DataKeys.DataKey;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// A batch sealed the way the phone seals one, to the account's current group key, with made-up payloads (a marker
/// and a counter, nothing health-like). The caller disposes the data key.
/// </summary>
internal static class SyntheticBatch
{
    public const string StepType = "HKQuantityTypeIdentifierStepCount";

    public static async Task<(BatchUpload Batch, DataKey DataKey)> SealAsync(
        IdentityHost host,
        Guid userId,
        IReadOnlyList<Guid> uuids,
        string payloadMarker = "synthetic",
        string group = "activity",
        string type = StepType,
        Func<int, string>? payload = null,
        (long StartUs, long EndUs)? span = null,
        long firstUs = 0)
    {
        await using var context = host.Contexts.For(userId);
        var keyEpoch = await context.Users.Select(u => u.KeyEpoch).SingleAsync();
        var groupKey = await context.GroupKeys.Where(g => g.Group == TypeGroupNames.Parse(group))
            .OrderByDescending(g => g.GroupEpoch).FirstAsync();
        var recipient = PublicKey.Import(KeyAgreementAlgorithm.X25519, groupKey.PublicKey, KeyBlobFormat.RawPublicKey);
        var (dataKey, sealedKey) = DataKeySealer.Create(recipient, new DataKeyContext(userId, group, groupKey.GroupEpoch));
        var samples = uuids.Select((uuid, i) =>
        {
            var (start, end) = span ?? (firstUs + (1_000_000 * i), firstUs + (1_000_000 * i) + 500);
            var aad = new SampleAad(userId, uuid, type, start, end, Guid.Empty, 1);
            var box = SamplePayloadCipher.Seal(dataKey, aad, Encoding.UTF8.GetBytes(payload?.Invoke(i) ?? payloadMarker + i));
            return new SampleUpload(uuid, type, aad.StartUs, aad.EndUs, aad.SourceId, 1, box[..SamplePayloadCipher.NonceSize], box[SamplePayloadCipher.NonceSize..]);
        }).ToList();
        var batch = new BatchUpload(
            Guid.NewGuid(),
            [],
            keyEpoch,
            group,
            groupKey.GroupEpoch,
            new DataKeyUpload(sealedKey.EncapsulatedKey, sealedKey.WrappedKey, sealedKey.CommitTag),
            samples);
        return (Hashed(batch), dataKey);
    }

    /// <summary>A batch of step counts sealed to the given group key, as a phone that holds the account's keys seals one.</summary>
    public static (BatchUpload Batch, DataKey DataKey) SealTo(
        Guid userId, int keyEpoch, string group, int groupEpoch, byte[] groupPublicKey, IReadOnlyList<Guid> uuids, string type = StepType)
    {
        var recipient = PublicKey.Import(KeyAgreementAlgorithm.X25519, groupPublicKey, KeyBlobFormat.RawPublicKey);
        var (dataKey, sealedKey) = DataKeySealer.Create(recipient, new DataKeyContext(userId, group, groupEpoch));
        var samples = uuids.Select((uuid, i) =>
        {
            var aad = new SampleAad(userId, uuid, type, 1_000_000L * i, (1_000_000L * i) + 500, Guid.Empty, 1);
            var box = SamplePayloadCipher.Seal(dataKey, aad, Encoding.UTF8.GetBytes("synthetic" + i));
            return new SampleUpload(uuid, type, aad.StartUs, aad.EndUs, aad.SourceId, 1, box[..SamplePayloadCipher.NonceSize], box[SamplePayloadCipher.NonceSize..]);
        }).ToList();
        var batch = new BatchUpload(
            Guid.NewGuid(), [], keyEpoch, group, groupEpoch, new DataKeyUpload(sealedKey.EncapsulatedKey, sealedKey.WrappedKey, sealedKey.CommitTag), samples);
        return (Hashed(batch), dataKey);
    }

    public static BatchUpload Hashed(BatchUpload batch) => batch with { ContentHash = BatchContentHash.Compute(batch) };
}
