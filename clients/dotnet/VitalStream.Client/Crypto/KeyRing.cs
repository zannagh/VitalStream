// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Client.Records;

namespace VitalStream.Client.Crypto;

/// <summary>
/// Opens the group keys of an answer with the private key, and the data keys with the group keys. Disposing it
/// overwrites the opened data keys; group keys are overwritten as soon as the data keys are open.
/// </summary>
internal sealed class KeyRing : IDisposable
{
    public const int KeyLength = 32;

    private readonly Dictionary<Guid, OpenedDataKey> dataKeys;

    private KeyRing(Guid userId, int openedGroups, Dictionary<Guid, OpenedDataKey> dataKeys)
    {
        UserId = userId;
        OpenedGroups = openedGroups;
        this.dataKeys = dataKeys;
    }

    public Guid UserId { get; }

    /// <summary>Gets how many group keys the private key opened.</summary>
    public int OpenedGroups { get; }

    /// <summary>Opens what it can. Throws only when the private key opens none of the group keys it was given.</summary>
    public static KeyRing Open(SealedKeys keys, byte[] privateKey)
    {
        var groups = OpenGroups(keys, privateKey);
        try
        {
            var opened = new Dictionary<Guid, OpenedDataKey>();
            foreach (var dataKey in keys.DataKeys ?? [])
            {
                if (dataKey?.Group is { } group
                    && groups.TryGetValue((group, dataKey.GroupEpoch), out var groupKey)
                    && OpenDataKey(dataKey, keys.UserId, groupKey) is { } key)
                {
                    if (opened.TryGetValue(dataKey.Id, out var replaced))
                    {
                        CryptographicOperations.ZeroMemory(replaced.Key);
                    }

                    opened[dataKey.Id] = key;
                }
            }

            return new KeyRing(keys.UserId, groups.Count, opened);
        }
        finally
        {
            foreach (var groupKey in groups.Values)
            {
                CryptographicOperations.ZeroMemory(groupKey);
            }
        }
    }

    public bool TryGet(Guid id, out OpenedDataKey key) => dataKeys.TryGetValue(id, out key!);

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var key in dataKeys.Values)
        {
            CryptographicOperations.ZeroMemory(key.Key);
        }
    }

    /// <summary>The commit tag a data key must carry: HMAC(HKDF(key, canon("VS1","commit")), canon("VS1","commit")).</summary>
    internal static byte[] CommitTag(byte[] dataKey)
    {
        var commit = Canon.Encode("VS1", "commit");
        var commitKey = Primitives.Hkdf(dataKey, commit);
        try
        {
            return HMACSHA256.HashData(commitKey, commit);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(commitKey);
        }
    }

    /// <summary>The data key, or null when it does not open, is not 32 bytes, or carries another commit tag.</summary>
    internal static OpenedDataKey? OpenDataKey(SealedRecordKey sealedKey, Guid userId, byte[] groupKey)
    {
        if (sealedKey is not { Enc: { } enc, Wrapped: { } wrapped, CommitTag: { } tag })
        {
            return null;
        }

        if (!TryOpen(() => Hpke.Open(groupKey, enc, Canon.Encode("VS1", "dek", userId, sealedKey.Group, (long)sealedKey.GroupEpoch), wrapped), out var key))
        {
            return null;
        }

        if (key.Length != KeyLength || !CryptographicOperations.FixedTimeEquals(CommitTag(key), tag))
        {
            CryptographicOperations.ZeroMemory(key);
            return null;
        }

        return new OpenedDataKey(sealedKey.Id, sealedKey.Group, key, tag);
    }

    private static Dictionary<(string Group, int Epoch), byte[]> OpenGroups(SealedKeys keys, byte[] privateKey)
    {
        var groups = new Dictionary<(string Group, int Epoch), byte[]>();
        var offered = 0;
        foreach (var sealedGroup in keys.Groups ?? [])
        {
            offered++;
            if (sealedGroup is not { Group: { } group, Enc: { } enc, Ciphertext: { } ciphertext })
            {
                continue;
            }

            byte[] Info() => Canon.Encode(
                "VS1", "receiver-wrap", keys.UserId, sealedGroup.WrapId, keys.CredentialId, (long)keys.KeyEpoch, group, (long)sealedGroup.GroupEpoch);
            if (TryOpen(() => Hpke.Open(privateKey, enc, Info(), ciphertext), out var groupKey) && groupKey.Length == KeyLength)
            {
                if (groups.TryGetValue((group, sealedGroup.GroupEpoch), out var replaced))
                {
                    CryptographicOperations.ZeroMemory(replaced);
                }

                groups[(group, sealedGroup.GroupEpoch)] = groupKey;
            }
        }

        if (groups.Count == 0 && offered > 0)
        {
            throw new CryptographicException("The private key opens none of the group keys; is it the one of this credential?");
        }

        return groups;
    }

    private static bool TryOpen(Func<byte[]> open, out byte[] result)
    {
        try
        {
            result = open();
            return true;
        }
        catch (Exception exception) when (exception is CryptographicException or ArgumentException or FormatException)
        {
            result = [];
            return false;
        }
    }
}
