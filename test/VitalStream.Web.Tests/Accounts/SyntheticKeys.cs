// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>Server-made keys and a signed server manifest, for the tests of the manifest anchor's server-manifest rules.</summary>
internal static class SyntheticKeys
{
    /// <summary>A user with an identity key and every group key sealed under a new root key, which the caller disposes.</summary>
    public static (RootKey RootKey, User User, List<GroupKey> Groups) Create(Guid userId)
    {
        var rootKey = RootKey.Create();
        using var identity = SigningKeys.Create();
        var user = new User
        {
            Id = userId,
            Name = "Synthetic Member",
            KeyEpoch = 1,
            IdentityPublicKey = SigningKeys.PublicKeyBytes(identity),
            WrappedIdentityKey = rootKey.SealPrivateKey(identity, RootSealSlot.Identity(userId, 1)),
        };
        var groups = Enum.GetValues<TypeGroup>().Select(group =>
        {
            using var key = GroupKeys.Create();
            var slot = RootSealSlot.Group(userId, 1, TypeGroupNames.NameOf(group), 1);
            return new GroupKey
            {
                UserId = userId,
                Group = group,
                GroupEpoch = 1,
                PublicKey = GroupKeys.PublicKeyBytes(key),
                WrappedPrivateKey = rootKey.SealPrivateKey(key, slot),
            };
        }).ToList();
        using var qsk = SigningKeys.Create();
        user.ManifestCounter = 1;
        user.Manifest = ManifestSigner.Sign(ManifestRows.Build(user, 1, SigningKeys.PublicKeyBytes(qsk), groups, null), identity);
        return (rootKey, user, groups);
    }
}
