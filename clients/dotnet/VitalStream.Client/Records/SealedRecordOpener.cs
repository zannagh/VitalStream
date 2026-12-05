// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Client.Crypto;

namespace VitalStream.Client.Records;

/// <summary>
/// Opens sealed records, from an API page or a webhook message, with your private key. Keys locked to another
/// credential or account are refused, so a server cannot slip in records of a bundle you never asked for.
/// </summary>
public sealed class SealedRecordOpener
{
    private readonly ReceiverKey key;
    private readonly Guid credentialId;
    private readonly object pinning = new();
    private Guid? userId;

    /// <summary>Initializes a new instance of the <see cref="SealedRecordOpener"/> class.</summary>
    /// <param name="key">The private key the credential's public key belongs to.</param>
    /// <param name="credentialId">The API credential, webhook or management key the keys must be locked to.</param>
    /// <param name="userId">The account the records must belong to. When null, the first bundle's account is kept and every later one must match.</param>
    public SealedRecordOpener(ReceiverKey key, Guid credentialId, Guid? userId = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        this.key = key;
        this.credentialId = credentialId;
        this.userId = userId;
    }

    /// <summary>Gets the account records must belong to; null until the first bundle when none was given.</summary>
    public Guid? UserId
    {
        get
        {
            lock (pinning)
            {
                return userId;
            }
        }
    }

    /// <summary>
    /// Opens every record. One that does not verify, is malformed, or comes with keys of another credential or account
    /// comes back as <see cref="RecordStatus.Refused"/>; the others still open.
    /// </summary>
    /// <exception cref="CryptographicException">The private key opens none of the group keys.</exception>
    public IReadOnlyList<OpenedRecord> Open(SealedKeys? keys, IReadOnlyList<SealedRecord?>? records)
    {
        if (records is null || records.Count == 0)
        {
            return [];
        }

        using var ring = keys is not null && IsOurs(keys) ? KeyRing.Open(keys, key.PrivateKeyBytes) : null;
        return [.. records.Select(record => OpenOne(ring, record))];
    }

    private static OpenedRecord OpenOne(KeyRing? ring, SealedRecord? record)
    {
        if (record is null)
        {
            return new OpenedRecord(SealedRecord.Malformed, RecordStatus.Refused, null);
        }

        if (record.IsDeleted)
        {
            return new OpenedRecord(record, RecordStatus.Deleted, null);
        }

        if (record.Change is null)
        {
            return new OpenedRecord(record, RecordStatus.Refused, null);
        }

        if (record.Ciphertext is null)
        {
            return new OpenedRecord(record, RecordStatus.Unavailable, null);
        }

        if (ring is null || record.DataKeyId is not { } id || !ring.TryGet(id, out var dataKey))
        {
            return new OpenedRecord(record, RecordStatus.Refused, null);
        }

        byte[]? payload;
        try
        {
            payload = SamplePayload.Open(dataKey, ring.UserId, record);
        }
        catch (ArgumentException)
        {
            payload = null;
        }

        return new OpenedRecord(record, payload is null ? RecordStatus.Refused : RecordStatus.Opened, payload);
    }

    private bool IsOurs(SealedKeys keys)
    {
        if (keys.CredentialId != credentialId)
        {
            return false;
        }

        lock (pinning)
        {
            userId ??= keys.UserId;
            return userId == keys.UserId;
        }
    }
}
