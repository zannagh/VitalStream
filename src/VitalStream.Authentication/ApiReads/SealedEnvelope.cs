// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Contracts.Api;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Hpke;
using VitalStream.Crypto.Wraps;
using StoredDataKey = VitalStream.Core.Entities.DataKey;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// Sealed records with the keys they need, for API answers, browser reads and webhook messages alike: records as stored,
/// the sealed data keys, and the reader's wraps of the group epochs used. Nothing is opened here.
/// </summary>
internal sealed record SealedEnvelope(SealedKeys Keys, IReadOnlyList<SealedRecord> Records)
{
    /// <summary>
    /// Loads the keys of <paramref name="rows"/> (with payloads). Key material of another size than VS1's is not loaded,
    /// so a row enlarged in the database cannot swell an answer; its records come without their ciphertext.
    /// </summary>
    public static Task<SealedEnvelope> LoadAsync(
        VitalStreamDbContext context, ApiCredential credential, IReadOnlyList<ReadRow> rows, CancellationToken cancellationToken) =>
        LoadAsync(context, SealedReader.Of(credential), rows, cancellationToken);

    /// <inheritdoc cref="LoadAsync(VitalStreamDbContext, ApiCredential, IReadOnlyList{ReadRow}, CancellationToken)"/>
    public static async Task<SealedEnvelope> LoadAsync(
        VitalStreamDbContext context, SealedReader reader, IReadOnlyList<ReadRow> rows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var ids = rows.Where(r => r.Ciphertext is not null).Select(r => r.DataKeyId).Distinct().ToList();
        var dataKeys = await context.DataKeys.AsNoTracking()
            .Where(k => ids.Contains(k.Id) && k.HpkeEnc.Length == Vs1Hpke.EncapsulatedKeySize
                && k.WrappedDek.Length == DataKeySealer.DataKeySize + Vs1Hpke.TagSize && k.CommitTag.Length == DataKeySealer.CommitTagSize)
            .ToListAsync(cancellationToken);
        var (wraps, keyEpoch) = ids.Count == 0 ? ([], reader.KeyEpoch)
            : reader.Kind == SealedReaderKind.BrowserGrant ? (await GrantWrapsAsync(context, reader.Id, cancellationToken), reader.KeyEpoch)
            : await CredentialWrapsAsync(context, reader, cancellationToken);
        var epochs = wraps.Select(w => (w.Group, w.Key.GroupEpoch)).ToHashSet();
        var usable = dataKeys.Where(k => epochs.Contains((k.Group, k.GroupEpoch))).ToDictionary(k => k.Id);
        var used = usable.Values.Select(k => (k.Group, k.GroupEpoch)).ToHashSet();
        var keys = new SealedKeys(
            reader.UserId,
            reader.Id,
            keyEpoch,
            [.. wraps.Where(w => used.Contains((w.Group, w.Key.GroupEpoch))).Select(w => w.Key)],
            [.. usable.Values.Select(Key)]);
        return new SealedEnvelope(keys, [.. rows.Select(r => Record(r, usable))]);
    }

    public override string ToString() => nameof(SealedEnvelope);

    // A credential's wraps share one key epoch: the credential's, or after the move to phone keys that of the phone's
    // grant, which the client needs to open them. Wraps of mixed epochs give none.
    private static async Task<(List<(TypeGroup Group, SealedGroupKey Key)> Wraps, int KeyEpoch)> CredentialWrapsAsync(
        VitalStreamDbContext context, SealedReader reader, CancellationToken cancellationToken)
    {
        var credentialId = reader.Id;
        var wraps = await context.KeyWraps
            .FromSql($"SELECT * FROM key_wraps WHERE octet_length(kdf::text) <= {ApiReadLimits.MaxKeyWrapBytes}")
            .AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Credential && w.CredentialId == credentialId
                && w.Nonce.Length + w.Ciphertext.Length <= ApiReadLimits.MaxKeyWrapBytes && (w.Salt == null || w.Salt.Length <= ApiReadLimits.MaxKeyWrapBytes))
            .ToListAsync(cancellationToken);
        if (wraps.Count == 0)
        {
            return await CredentialGrantWrapsAsync(context, reader, cancellationToken);
        }

        var epochs = wraps.Select(w => w.KeyEpoch).Distinct().ToList();
        return epochs.Count > 1 ? ([], reader.KeyEpoch)
            : ([.. wraps.Select(w => (w.Group!.Value, new SealedGroupKey(w.Id, TypeGroupNames.NameOf(w.Group!.Value), w.GroupEpoch!.Value, w.Nonce, w.Ciphertext)))],
                epochs.Count == 1 ? epochs[0] : reader.KeyEpoch);
    }

    // After the move to phone keys: the wraps of the credential's grant from the phone, under the grant's key epoch.
    private static async Task<(List<(TypeGroup Group, SealedGroupKey Key)> Wraps, int KeyEpoch)> CredentialGrantWrapsAsync(
        VitalStreamDbContext context, SealedReader reader, CancellationToken cancellationToken)
    {
        var grant = await context.CredentialGrants.AsNoTracking()
            .Where(g => g.CredentialId == reader.Id && g.KeyEpoch <= int.MaxValue)
            .Select(g => new { g.Id, g.KeyEpoch })
            .SingleOrDefaultAsync(cancellationToken);
        if (grant is null)
        {
            return ([], reader.KeyEpoch);
        }

        var wraps = await context.CredentialGrantWraps.AsNoTracking()
            .Where(w => w.GrantId == grant.Id && w.GroupEpoch <= int.MaxValue
                && w.Enc.Length == ReceiverWraps.EncapsulatedKeySize && w.Ciphertext.Length == ReceiverWraps.CiphertextSize)
            .ToListAsync(cancellationToken);
        return ([.. wraps.Select(w => (w.Group, new SealedGroupKey(w.Id, TypeGroupNames.NameOf(w.Group), (int)w.GroupEpoch, w.Enc, w.Ciphertext)))],
            (int)grant.KeyEpoch);
    }

    // The phone's wraps of a browser grant, at the sizes of VS1's receiver wraps only; data keys have int group epochs.
    private static async Task<List<(TypeGroup Group, SealedGroupKey Key)>> GrantWrapsAsync(
        VitalStreamDbContext context, Guid grantId, CancellationToken cancellationToken)
    {
        var wraps = await context.BrowserGrantWraps.AsNoTracking()
            .Where(w => w.GrantId == grantId && w.GroupEpoch <= int.MaxValue
                && w.Enc.Length == ReceiverWraps.EncapsulatedKeySize && w.Ciphertext.Length == ReceiverWraps.CiphertextSize)
            .ToListAsync(cancellationToken);
        return [.. wraps.Select(w => (w.Group, new SealedGroupKey(w.Id, TypeGroupNames.NameOf(w.Group), (int)w.GroupEpoch, w.Enc, w.Ciphertext)))];
    }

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
