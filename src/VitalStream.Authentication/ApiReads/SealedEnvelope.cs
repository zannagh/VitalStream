// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Contracts.Api;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Hpke;
using StoredDataKey = VitalStream.Core.Entities.DataKey;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// Sealed records with the keys they need, for API answers and webhook messages alike: records as stored, the sealed data
/// keys, and the credential's wraps of the group epochs used. Nothing is opened here.
/// </summary>
internal sealed record SealedEnvelope(SealedKeys Keys, IReadOnlyList<SealedRecord> Records)
{
    /// <summary>
    /// Loads the keys of <paramref name="rows"/> (with payloads). Key material of another size than VS1's is not loaded,
    /// so a row enlarged in the database cannot swell an answer; its records come without their ciphertext.
    /// </summary>
    public static async Task<SealedEnvelope> LoadAsync(
        VitalStreamDbContext context, ApiCredential credential, IReadOnlyList<ReadRow> rows, CancellationToken cancellationToken)
    {
        var ids = rows.Where(r => r.Ciphertext is not null).Select(r => r.DataKeyId).Distinct().ToList();
        var dataKeys = await context.DataKeys.AsNoTracking()
            .Where(k => ids.Contains(k.Id) && k.HpkeEnc.Length == Vs1Hpke.EncapsulatedKeySize
                && k.WrappedDek.Length == DataKeySealer.DataKeySize + Vs1Hpke.TagSize && k.CommitTag.Length == DataKeySealer.CommitTagSize)
            .ToListAsync(cancellationToken);
        var credentialId = credential.Id;
        var wraps = ids.Count == 0 ? [] : await context.KeyWraps
            .FromSql($"SELECT * FROM key_wraps WHERE octet_length(kdf::text) <= {ApiReadLimits.MaxKeyWrapBytes}")
            .AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Credential && w.CredentialId == credentialId
                && w.Nonce.Length + w.Ciphertext.Length <= ApiReadLimits.MaxKeyWrapBytes && (w.Salt == null || w.Salt.Length <= ApiReadLimits.MaxKeyWrapBytes))
            .ToListAsync(cancellationToken);
        var epochs = wraps.Select(w => (w.Group!.Value, w.GroupEpoch!.Value)).ToHashSet();
        var usable = dataKeys.Where(k => epochs.Contains((k.Group, k.GroupEpoch))).ToDictionary(k => k.Id);
        var used = usable.Values.Select(k => (k.Group, k.GroupEpoch)).ToHashSet();
        var keys = new SealedKeys(
            credential.UserId,
            credential.Id,
            credential.KeyEpoch,
            [.. wraps.Where(w => used.Contains((w.Group!.Value, w.GroupEpoch!.Value))).Select(Wrap)],
            [.. usable.Values.Select(Key)]);
        return new SealedEnvelope(keys, [.. rows.Select(r => Record(r, usable))]);
    }

    public override string ToString() => nameof(SealedEnvelope);

    private static SealedGroupKey Wrap(KeyWrap wrap) =>
        new(wrap.Id, TypeGroupNames.NameOf(wrap.Group!.Value), wrap.GroupEpoch!.Value, wrap.Nonce, wrap.Ciphertext);

    private static SealedRecordKey Key(StoredDataKey key) =>
        new(key.Id, TypeGroupNames.NameOf(key.Group), key.GroupEpoch, key.HpkeEnc, key.WrappedDek, key.CommitTag);

    private static SealedRecord Record(ReadRow row, Dictionary<Guid, StoredDataKey> usable)
    {
        var record = new SealedRecord(row.Deleted ? "deleted" : "stored", row.ChangeSeq, row.Uuid, row.Type, TypeGroupNames.NameOf(row.Group));
        if (row.Deleted)
        {
            return record;
        }

        // A data key of another group would never open the record.
        var opens = usable.TryGetValue(row.DataKeyId, out var key) && key.Group == row.Group && row.Nonce is not null && row.Ciphertext is not null;
        return record with
        {
            StartUs = row.StartUs, EndUs = row.EndUs, SourceId = row.SourceId, PayloadVersion = row.PayloadVersion, DataKeyId = row.DataKeyId,
            Nonce = opens ? row.Nonce : null, Ciphertext = opens ? row.Ciphertext : null,
        };
    }
}
