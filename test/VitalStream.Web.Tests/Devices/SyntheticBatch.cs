// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using Microsoft.EntityFrameworkCore;
using NSec.Cryptography;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Payload;
using VitalStream.Crypto.PhoneKeys;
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
        var (keyEpoch, groupEpoch, publicKey) = await RecipientAsync(host, userId, group);
        var recipient = PublicKey.Import(KeyAgreementAlgorithm.X25519, publicKey, KeyBlobFormat.RawPublicKey);
        var (dataKey, sealedKey) = DataKeySealer.Create(recipient, new DataKeyContext(userId, group, groupEpoch));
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
            groupEpoch,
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

    /// <summary>
    /// The key a phone seals <paramref name="group"/> to: on an account whose phone holds the keys, the one its newest stored
    /// manifest lists; on an account whose server holds them, the server's newest group key row. An account set to phone
    /// keys without a stored phone manifest has nothing a phone could seal to, whatever server key rows it still holds.
    /// </summary>
    private static async Task<(int KeyEpoch, int GroupEpoch, byte[] PublicKey)> RecipientAsync(IdentityHost host, Guid userId, string group)
    {
        await using var context = host.Contexts.For(userId);
        var signed = await context.PhoneManifests.OrderByDescending(m => m.Counter).Select(m => m.Signed).FirstOrDefaultAsync();
        if (signed is not null)
        {
            var (manifest, _, _, _) = PhoneManifestCodec.Parse(signed);
            var listed = manifest.Groups.Single(g => g.Group == group);
            return ((int)manifest.KeyEpoch, (int)listed.GroupEpoch, listed.PublicKey);
        }

        var user = await context.Users.Select(u => new { u.KeyAuthority, u.KeyEpoch }).SingleAsync();
        if (user.KeyAuthority == KeyAuthority.Phone)
        {
            throw new InvalidOperationException("This account's phone holds the keys but has no stored phone manifest to seal to.");
        }

        var groupKey = await context.GroupKeys.Where(g => g.Group == TypeGroupNames.Parse(group))
            .OrderByDescending(g => g.GroupEpoch).FirstAsync();
        return (user.KeyEpoch, groupKey.GroupEpoch, groupKey.PublicKey);
    }
}
