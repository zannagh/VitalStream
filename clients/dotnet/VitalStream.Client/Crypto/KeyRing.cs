// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Client.Records;

namespace VitalStream.Client.Crypto;

/// <summary>Opens the group keys of an answer with the private key, and the data keys with the group keys.</summary>
internal sealed class KeyRing
{
    private readonly Dictionary<Guid, OpenedDataKey> dataKeys;

    private KeyRing(Guid userId, Dictionary<Guid, OpenedDataKey> dataKeys)
    {
        UserId = userId;
        this.dataKeys = dataKeys;
    }

    public Guid UserId { get; }

    /// <summary>Opens what it can. Throws only when the private key opens none of the group keys it was given.</summary>
    public static KeyRing Open(SealedKeys keys, byte[] privateKey)
    {
        var groups = new Dictionary<(string Group, int Epoch), byte[]>();
        foreach (var sealedGroup in keys.Groups)
        {
            var info = Canon.Encode(
                "VS1", "receiver-wrap", keys.UserId, sealedGroup.WrapId, keys.CredentialId, (long)keys.KeyEpoch, sealedGroup.Group, (long)sealedGroup.GroupEpoch);
            if (TryOpen(() => Hpke.Open(privateKey, sealedGroup.Enc, info, sealedGroup.Ciphertext), out var groupKey))
            {
                groups[(sealedGroup.Group, sealedGroup.GroupEpoch)] = groupKey;
            }
        }

        if (groups.Count == 0 && keys.Groups.Count > 0)
        {
            throw new CryptographicException("The private key opens none of the group keys; is it the one of this credential?");
        }

        var opened = new Dictionary<Guid, OpenedDataKey>();
        foreach (var dataKey in keys.DataKeys)
        {
            if (groups.TryGetValue((dataKey.Group, dataKey.GroupEpoch), out var groupKey) && OpenDataKey(dataKey, keys.UserId, groupKey) is { } key)
            {
                opened[dataKey.Id] = key;
            }
        }

        return new KeyRing(keys.UserId, opened);
    }

    public bool TryGet(Guid id, out OpenedDataKey key) => dataKeys.TryGetValue(id, out key!);

    /// <summary>The commit tag a data key must carry: HMAC(HKDF(key, canon("VS1","commit")), canon("VS1","commit")).</summary>
    internal static byte[] CommitTag(byte[] dataKey)
    {
        var commit = Canon.Encode("VS1", "commit");
        return HMACSHA256.HashData(Primitives.Hkdf(dataKey, commit), commit);
    }

    internal static OpenedDataKey? OpenDataKey(SealedRecordKey sealedKey, Guid userId, byte[] groupKey)
    {
        var info = Canon.Encode("VS1", "dek", userId, sealedKey.Group, (long)sealedKey.GroupEpoch);
        if (!TryOpen(() => Hpke.Open(groupKey, sealedKey.Enc, info, sealedKey.Wrapped), out var key)
            || !CryptographicOperations.FixedTimeEquals(CommitTag(key), sealedKey.CommitTag))
        {
            return null;
        }

        return new OpenedDataKey(sealedKey.Id, sealedKey.Group, key, sealedKey.CommitTag);
    }

    private static bool TryOpen(Func<byte[]> open, out byte[] result)
    {
        try
        {
            result = open();
            return true;
        }
        catch (CryptographicException)
        {
            result = [];
            return false;
        }
    }
}
