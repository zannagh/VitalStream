// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>An account's keys made directly, so tests can choose the KDF parameters or tamper with rows.</summary>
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

    /// <summary>An empty manifest anchor on a fresh file: each account adopts the first manifest it is asked about.</summary>
    public static ManifestAnchors Anchors() => new(
        Microsoft.Extensions.Options.Options.Create(new InstanceKeyOptions
        {
            AnchorFile = Path.Combine(Path.GetTempPath(), "vitalstream-anchors-" + Guid.NewGuid().ToString("N"), "anchors.json"),
        }),
        TimeProvider.System);

    /// <summary>
    /// Gives a seeded account keys whose passphrase wrap uses <paramref name="kdf"/>; returns the wrap's id. With
    /// <paramref name="queueSigningPublicKey"/>, it also gets manifest 1 listing that queue-signing key.
    /// </summary>
    public static async Task<Guid> SeedAsync(
        BoundContextFactory contexts,
        Guid userId,
        string passphrase,
        KdfParameters kdf,
        byte[]? queueSigningPublicKey = null)
    {
        var (rootKey, made, groups) = Create(userId);
        using var owned = rootKey;
        using var instance = InstanceKeys.Load(TestKeyFile.Path);
        var wrapId = Guid.NewGuid();
        var wrapped = RootKeyWraps.WrapWithPassphrase(rootKey, new WrapHeader(userId, wrapId, 1), passphrase, instance.Pepper, kdf);
        await using var context = contexts.For(userId);
        var user = await context.Users.SingleAsync();
        (user.KeyEpoch, user.IdentityPublicKey, user.WrappedIdentityKey) = (1, made.IdentityPublicKey, made.WrappedIdentityKey);

        // Every seeded account gets manifest 1: keys are only ever opened for an account whose manifest is anchored.
        using (var identity = rootKey.OpenPrivateKey(RootSealSlot.Identity(userId, 1), made.WrappedIdentityKey!))
        {
            user.Manifest = ManifestSigner.Sign(ManifestRows.Build(user, 1, queueSigningPublicKey ?? instance.QueueSigningPublicKey, groups, null), identity);
            user.ManifestCounter = 1;
        }

        context.GroupKeys.AddRange(groups);
        context.KeyWraps.Add(new KeyWrap
        {
            Id = wrapId,
            UserId = userId,
            Kind = KeyWrapKind.Passphrase,
            KeyEpoch = 1,
            Kdf = KdfPolicy.ToJson(kdf),
            PepperId = instance.Pepper.Id,
            Salt = wrapped.Salt,
            Nonce = wrapped.Nonce,
            Ciphertext = wrapped.Ciphertext,
        });
        await context.SaveChangesAsync();
        return wrapId;
    }
}
