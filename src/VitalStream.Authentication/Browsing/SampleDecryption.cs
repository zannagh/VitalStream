// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Payload;
using DataKey = VitalStream.Core.Entities.DataKey;
using OpenedDataKey = VitalStream.Crypto.DataKeys.DataKey;

namespace VitalStream.Authentication.Browsing;

/// <summary>Opens stored samples with a session's keys. Each data key is opened once and dropped when this is disposed.</summary>
internal sealed class SampleDecryption(
    Guid userId, UnlockedKeys keys, IReadOnlyDictionary<Guid, DataKey> dataKeys, int maxChars = SampleBrowser.MaxPayloadChars) : IDisposable
{
    private readonly Dictionary<Guid, OpenedDataKey?> opened = [];

    public DecryptedSample Read(SampleRow sample)
    {
        var payload = sample.TooLarge ? null : Open(sample);
        var shortened = payload?.Length > maxChars;
        return new DecryptedSample(
            sample.StartUs,
            sample.EndUs,
            shortened ? PayloadText.Prefix(payload!, maxChars) : payload,
            shortened,
            sample.TooLarge,
            sample.Uuid);
    }

    public void Dispose()
    {
        foreach (var key in opened.Values)
        {
            key?.Dispose();
        }

        opened.Clear();
    }

    // A row that does not open, whatever the reason in it, is one unreadable sample, not a failed page.
    private string? Open(SampleRow sample)
    {
        if (DataKeyFor(sample.DataKeyId) is not { } dataKey || sample.Nonce is null || sample.Ciphertext is null)
        {
            return null;
        }

        var aad = new SampleAad(
            userId, sample.Uuid, sample.Type, sample.StartUs, sample.EndUs, sample.SourceId, sample.PayloadVersion);
        byte[]? plaintext = null;
        try
        {
            plaintext = SamplePayloadCipher.Open(dataKey, aad, [.. sample.Nonce, .. sample.Ciphertext]);
            return Encoding.UTF8.GetString(plaintext);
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
        if (!opened.TryGetValue(id, out var key))
        {
            key = dataKeys.TryGetValue(id, out var stored) ? OpenDataKey(stored) : null;
            opened[id] = key;
        }

        return key;
    }

    private OpenedDataKey? OpenDataKey(DataKey stored)
    {
        if (!keys.AllGroupKeys.TryGetValue((stored.Group, stored.GroupEpoch), out var groupKey))
        {
            return null;
        }

        try
        {
            return DataKeySealer.Open(
                groupKey,
                new DataKeyContext(userId, TypeGroupNames.NameOf(stored.Group), stored.GroupEpoch),
                new SealedDataKey(stored.HpkeEnc, stored.WrappedDek, stored.CommitTag));
        }
        catch (Exception exception) when (exception is CryptographicException or ArgumentException)
        {
            return null;
        }
    }
}
