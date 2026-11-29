// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NSec.Cryptography;
using VitalStream.Authentication.Credentials;
using VitalStream.Contracts.Api;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Hpke;
using VitalStream.Crypto.Payload;
using VitalStream.Crypto.Wraps;
using OpenedDataKey = VitalStream.Crypto.DataKeys.DataKey;
using StoredDataKey = VitalStream.Core.Entities.DataKey;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// Decrypts samples for one API request with what the presented secret opens: its access key, then the credential's
/// wraps of the readable groups' keys (any epoch it holds), then each batch's data key, then the payload, whose
/// associated data binds the account, sample, type, times and group. A row of a group the credential cannot read, or
/// one that does not open for any reason, comes back as unreadable; it never fails the request. Every key opened is
/// disposed with this object, and plaintext bytes are cleared once decoded.
/// </summary>
internal sealed class SampleOpener(ApiReadAccess access, Dictionary<Guid, StoredDataKey> stored, List<KeyWrap> wraps) : IDisposable
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly Dictionary<(TypeGroup, int), Key?> groupKeys = [];

    private readonly Dictionary<Guid, OpenedDataKey?> dataKeys = [];

    private CredentialAccessKey? accessKey;

    private bool accessTried;

    /// <summary>Loads the data keys and the credential's group wraps that <paramref name="rows"/> need.</summary>
    public static async Task<SampleOpener> LoadAsync(VitalStreamDbContext context, ApiReadAccess access, IReadOnlyList<ReadRow> rows, CancellationToken cancellationToken)
    {
        var ids = rows.Where(r => r.Ciphertext is not null && access.CanRead(r.Group)).Select(r => r.DataKeyId).Distinct().ToList();
        if (ids.Count == 0)
        {
            return new SampleOpener(access, [], []);
        }

        // Key material of another size than VS1's, and a wrap whose parts or KDF description are oversized, is not
        // loaded, so a row enlarged in the database cannot make a read load it; such a key does not open and its
        // samples read as unreadable.
        var keys = await context.DataKeys.AsNoTracking()
            .Where(k => ids.Contains(k.Id) && k.HpkeEnc.Length == Vs1Hpke.EncapsulatedKeySize
                && k.WrappedDek.Length == DataKeySealer.DataKeySize + Vs1Hpke.TagSize && k.CommitTag.Length == DataKeySealer.CommitTagSize)
            .ToListAsync(cancellationToken);
        var credentialId = access.Credential.Id;
        var wraps = await context.KeyWraps
            .FromSql($"SELECT * FROM key_wraps WHERE octet_length(kdf::text) <= {ApiReadLimits.MaxKeyWrapBytes}")
            .AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Credential && w.CredentialId == credentialId
                && w.Nonce.Length + w.Ciphertext.Length <= ApiReadLimits.MaxKeyWrapBytes && (w.Salt == null || w.Salt.Length <= ApiReadLimits.MaxKeyWrapBytes))
            .ToListAsync(cancellationToken);
        return new SampleOpener(
            access,
            keys.Where(k => access.CanRead(k.Group)).ToDictionary(k => k.Id),
            [.. wraps.Where(w => w.Group is { } g && access.CanRead(g))]);
    }

    public ApiSample Read(ReadRow row)
    {
        var payload = row.TooLarge ? null : Open(row);
        var status = payload is not null ? PayloadStatus.Ok : row.TooLarge ? PayloadStatus.TooLarge : PayloadStatus.Unreadable;
        return new ApiSample(row.Uuid, row.Type, TypeGroupNames.NameOf(row.Group), row.StartUs, row.EndUs, row.SourceId, row.PayloadVersion, status, payload);
    }

    public void Dispose()
    {
        foreach (var key in dataKeys.Values)
        {
            key?.Dispose();
        }

        foreach (var key in groupKeys.Values)
        {
            key?.Dispose();
        }

        accessKey?.Dispose();
        dataKeys.Clear();
        groupKeys.Clear();
    }

    private string? Open(ReadRow row)
    {
        if (!access.CanRead(row.Group) || row.Nonce is null || row.Ciphertext is null || DataKeyFor(row.DataKeyId) is not { } dataKey)
        {
            return null;
        }

        var aad = new SampleAad(access.Credential.UserId, row.Uuid, row.Type, row.StartUs, row.EndUs, row.SourceId, row.PayloadVersion);
        byte[]? plaintext = null;
        try
        {
            plaintext = SamplePayloadCipher.Open(dataKey, aad, [.. row.Nonce, .. row.Ciphertext]);
            return StrictUtf8.GetString(plaintext);
        }
        catch (Exception exception) when (exception is CryptographicException or ArgumentException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private OpenedDataKey? DataKeyFor(Guid id)
    {
        if (!dataKeys.TryGetValue(id, out var opened))
        {
            opened = stored.TryGetValue(id, out var row) && GroupKeyFor(row.Group, row.GroupEpoch) is { } groupKey ? OpenDataKey(groupKey, row) : null;
            dataKeys[id] = opened;
        }

        return opened;
    }

    private OpenedDataKey? OpenDataKey(Key groupKey, StoredDataKey row)
    {
        try
        {
            return DataKeySealer.Open(
                groupKey,
                new DataKeyContext(access.Credential.UserId, TypeGroupNames.NameOf(row.Group), row.GroupEpoch),
                new SealedDataKey(row.HpkeEnc, row.WrappedDek, row.CommitTag));
        }
        catch (Exception exception) when (exception is CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    private Key? GroupKeyFor(TypeGroup group, int epoch)
    {
        if (!groupKeys.TryGetValue((group, epoch), out var key))
        {
            var wrap = wraps.FirstOrDefault(w => w.Group == group && w.GroupEpoch == epoch);
            key = wrap is not null && AccessKey() is { } opened ? OpenGroupKey(opened, wrap) : null;
            groupKeys[(group, epoch)] = key;
        }

        return key;
    }

    private static Key? OpenGroupKey(CredentialAccessKey opened, KeyWrap wrap)
    {
        try
        {
            return CredentialKeyRows.OpenGroupWrap(opened, wrap);
        }
        catch (Exception exception) when (exception is CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    private CredentialAccessKey? AccessKey()
    {
        if (!accessTried)
        {
            accessTried = true;
            var credential = access.Credential;
            try
            {
                accessKey = credential.AccessWrapNonce is null || credential.AccessWrapCiphertext is null
                    ? null
                    : CredentialAccessKey.OpenWithSecret(
                        CredentialKeyRows.AccessHeader(credential),
                        access.Secret,
                        new WrappedKey(null, credential.AccessWrapNonce, credential.AccessWrapCiphertext));
            }
            catch (Exception exception) when (exception is CryptographicException or ArgumentException)
            {
                accessKey = null;
            }
        }

        return accessKey;
    }
}
