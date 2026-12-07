// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// An unlocked account's keys: the root key, the identity key and every epoch of each group's key (older epochs
/// stay readable after a rotation, for data sealed to them), all in libsodium memory. Every opened private key is checked against the public key stored beside it, so a database writer who swaps
/// <c>group_keys.public_key</c> (to have new data sealed to a key they hold) is caught at unlock. Disposing zeroes and
/// frees all of them.
/// </summary>
public sealed class UnlockedKeys : IDisposable
{
    private readonly Dictionary<(TypeGroup Group, int Epoch), Key> all = [];

    private readonly Dictionary<TypeGroup, (int Epoch, Key Key)> groups = [];

    private UnlockedKeys(RootKey rootKey) => RootKey = rootKey;

    public RootKey RootKey { get; }

    public Key? IdentityKey { get; private set; }

    /// <summary>Gets the key epoch these keys belong to, as the account row said when they were opened.</summary>
    public int KeyEpoch { get; private set; }

    /// <summary>Gets the identity public key of that epoch.</summary>
    public byte[] IdentityPublicKey { get; private set; } = [];

    /// <summary>Gets the newest key of each group, the one new data is sealed to.</summary>
    public IReadOnlyDictionary<TypeGroup, (int Epoch, Key Key)> Groups => groups;

    /// <summary>Gets every epoch of every group's key, for data sealed before a rotation.</summary>
    public IReadOnlyDictionary<(TypeGroup Group, int Epoch), Key> AllGroupKeys => all;

    /// <summary>
    /// Opens the identity key and every group key under <paramref name="rootKey"/>, which the result then
    /// owns (also when this throws, it is disposed). The account's stored identity key must be the one of its manifest
    /// that <paramref name="anchors"/> vouches for (outside the database), so a root key, identity key, group keys and
    /// wraps someone planted in the database never unlock a session, however well they open.
    /// </summary>
    /// <exception cref="CryptographicException">A key does not open, does not match its stored public key, or is not the anchored one.</exception>
    public static UnlockedKeys Open(RootKey rootKey, User user, IEnumerable<GroupKey> groupKeys, ManifestAnchors anchors)
    {
        ArgumentNullException.ThrowIfNull(anchors);
        var keys = new UnlockedKeys(rootKey);
        try
        {
            if (user.WrappedIdentityKey is null || user.IdentityPublicKey is null)
            {
                throw new CryptographicException("The account has no identity key.");
            }

            if (!anchors.VouchesFor(user))
            {
                throw new CryptographicException("The account's identity key is not the anchored one.");
            }

            keys.IdentityKey = rootKey.OpenPrivateKey(RootSealSlot.Identity(user.Id, user.KeyEpoch), user.WrappedIdentityKey);
            Expect(SigningKeys.PublicKeyBytes(keys.IdentityKey), user.IdentityPublicKey);
            keys.KeyEpoch = user.KeyEpoch;
            keys.IdentityPublicKey = user.IdentityPublicKey;
            foreach (var row in groupKeys.OrderBy(g => g.GroupEpoch))
            {
                var slot = RootSealSlot.Group(user.Id, user.KeyEpoch, TypeGroupNames.NameOf(row.Group), row.GroupEpoch);
                var key = rootKey.OpenPrivateKey(slot, row.WrappedPrivateKey);
                keys.Add(row.Group, row.GroupEpoch, key);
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

    /// <summary>
    /// Whether these are the account's current keys: same key epoch and identity key as <paramref name="user"/>, whose keys
    /// the server still holds. Keys a session opened before a rotation, recovery, reset or the move to phone keys are stale
    /// and must not be used to change anything.
    /// </summary>
    public bool AreCurrentFor(User user) =>
        user.KeyAuthority == KeyAuthority.Server && user.KeyEpoch == KeyEpoch && user.IdentityPublicKey is not null
        && user.IdentityPublicKey.AsSpan().SequenceEqual(IdentityPublicKey);

    /// <summary>Takes over a group key made by a rotation in this session; it becomes the group's newest key.</summary>
    public void Add(TypeGroup group, int epoch, Key key)
    {
        if (!all.TryAdd((group, epoch), key))
        {
            key.Dispose();
            throw new InvalidOperationException("The group key epoch is already held.");
        }

        if (!groups.TryGetValue(group, out var current) || current.Epoch < epoch)
        {
            groups[group] = (epoch, key);
        }
    }

    public void Dispose()
    {
        RootKey.Dispose();
        IdentityKey?.Dispose();
        foreach (var key in all.Values)
        {
            key.Dispose();
        }

        all.Clear();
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
