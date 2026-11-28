// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// An unlocked account's keys: the root key, the identity key and the current key of each group, all in libsodium
/// memory. Every opened private key is checked against the public key stored beside it, so a database writer who swaps
/// <c>group_keys.public_key</c> (to have new data sealed to a key they hold) is caught at unlock. Disposing zeroes and
/// frees all of them.
/// </summary>
public sealed class UnlockedKeys : IDisposable
{
    private readonly Dictionary<TypeGroup, (int Epoch, Key Key)> groups = [];

    private UnlockedKeys(RootKey rootKey) => RootKey = rootKey;

    public RootKey RootKey { get; }

    public Key? IdentityKey { get; private set; }

    public IReadOnlyDictionary<TypeGroup, (int Epoch, Key Key)> Groups => groups;

    /// <summary>
    /// Opens the identity key and the newest key of every group under <paramref name="rootKey"/>, which the result then
    /// owns (also when this throws, it is disposed).
    /// </summary>
    /// <exception cref="CryptographicException">A key does not open, or does not match its stored public key.</exception>
    public static UnlockedKeys Open(RootKey rootKey, User user, IEnumerable<GroupKey> groupKeys)
    {
        var keys = new UnlockedKeys(rootKey);
        try
        {
            if (user.WrappedIdentityKey is null || user.IdentityPublicKey is null)
            {
                throw new CryptographicException("The account has no identity key.");
            }

            keys.IdentityKey = rootKey.OpenPrivateKey(RootSealSlot.Identity(user.Id, user.KeyEpoch), user.WrappedIdentityKey);
            Expect(SigningKeys.PublicKeyBytes(keys.IdentityKey), user.IdentityPublicKey);
            foreach (var row in groupKeys.GroupBy(g => g.Group).Select(g => g.MaxBy(k => k.GroupEpoch)!))
            {
                var slot = RootSealSlot.Group(user.Id, user.KeyEpoch, TypeGroupNames.NameOf(row.Group), row.GroupEpoch);
                var key = rootKey.OpenPrivateKey(slot, row.WrappedPrivateKey);
                keys.groups[row.Group] = (row.GroupEpoch, key);
                Expect(GroupKeys.PublicKeyBytes(key), row.PublicKey);
            }

            return keys;
        }
        catch
        {
            keys.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        RootKey.Dispose();
        IdentityKey?.Dispose();
        foreach (var (_, key) in groups.Values)
        {
            key.Dispose();
        }

        groups.Clear();
    }

    public override string ToString() => nameof(UnlockedKeys);

    private static void Expect(byte[] opened, byte[] stored)
    {
        if (!CryptographicOperations.FixedTimeEquals(opened, stored))
        {
            throw new CryptographicException("A private key does not match its stored public key.");
        }
    }
}
