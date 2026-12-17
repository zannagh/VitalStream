// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Identity;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Server-made keys for a seeded account, as the passphrase setup made them before setup moved to the phone, for the
/// tests of the server-keyed core still in the code: a root key wrapped under a passphrase (at the KDF target) and a
/// recovery code, an identity key, one key per group sealed under the root key, all in the next key epoch, and the next
/// manifest, anchored. Nothing opens these keys any more.
/// </summary>
internal static class AccountSetupFlows
{
    public const string Passphrase = "synthetic setup passphrase with six plain words";

    /// <summary>Gives the account its keys; returns the passphrase and the recovery code.</summary>
    public static async Task<(string Passphrase, string RecoveryCode)> SetUpAsync(IdentityHost host, Guid userId)
    {
        var instance = host.Factory.Services.GetRequiredService<InstanceKeys>();
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        var kdf = host.Factory.Services.GetRequiredService<KdfPolicy>().Target;
        using var rootKey = RootKey.Create();
        using var identity = SigningKeys.Create();
        using var code = RecoveryCode.Create();
        await using var context = host.Contexts.For(userId);
        var user = await context.Users.SingleAsync();
        var epoch = user.KeyEpoch + 1;
        var groups = Enum.GetValues<TypeGroup>().Select(group => SealedGroup(rootKey, userId, epoch, group)).ToList();
        user.KeyEpoch = epoch;
        user.ConsentVersion = ConsentText.Version;
        user.ConsentedAt = host.Clock.GetUtcNow();
        user.IdentityPublicKey = SigningKeys.PublicKeyBytes(identity);
        user.WrappedIdentityKey = rootKey.SealPrivateKey(identity, RootSealSlot.Identity(userId, epoch));
        user.ManifestCounter = Math.Max(user.ManifestCounter + 1, host.Clock.GetUtcNow().ToUnixTimeMilliseconds());
        user.Manifest = ManifestSigner.Sign(ManifestRows.Build(user, user.ManifestCounter, instance.QueueSigningPublicKey, groups, null), identity);
        context.GroupKeys.AddRange(groups);
        context.KeyWraps.Add(Wrap(userId, epoch, KeyWrapKind.Passphrase, KdfPolicy.ToJson(kdf), instance.Pepper.Id, id =>
            RootKeyWraps.WrapWithPassphrase(rootKey, new WrapHeader(userId, id, epoch), Passphrase, instance.Pepper, kdf)));
        context.KeyWraps.Add(Wrap(userId, epoch, KeyWrapKind.Recovery, KdfPolicy.RecoveryJson, null, id =>
            RootKeyWraps.WrapWithRecoveryCode(rootKey, new WrapHeader(userId, id, epoch), code)));
        anchors.Propose(userId, user.Manifest);
        await context.SaveChangesAsync();
        anchors.Confirm(userId, user.Manifest);
        return (Passphrase, code.Format());
    }

    /// <summary>Seeds an account, signs it in and gives it its keys.</summary>
    public static async Task<(Guid UserId, Browser Browser, string Passphrase, string RecoveryCode)> SetUpAccountAsync(IdentityHost host)
    {
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (passphrase, code) = await SetUpAsync(host, userId);
        return (userId, browser, passphrase, code);
    }

    private static GroupKey SealedGroup(RootKey rootKey, Guid userId, int epoch, TypeGroup group)
    {
        using var key = GroupKeys.Create();
        return new GroupKey
        {
            UserId = userId,
            Group = group,
            GroupEpoch = 1,
            PublicKey = GroupKeys.PublicKeyBytes(key),
            WrappedPrivateKey = rootKey.SealPrivateKey(key, RootSealSlot.Group(userId, epoch, TypeGroupNames.NameOf(group), 1)),
        };
    }

    private static KeyWrap Wrap(Guid userId, int epoch, KeyWrapKind kind, string kdf, string? pepperId, Func<Guid, WrappedKey> wrap)
    {
        var id = Guid.NewGuid();
        var wrapped = wrap(id);
        return new KeyWrap
        {
            Id = id,
            UserId = userId,
            Kind = kind,
            KeyEpoch = epoch,
            Kdf = kdf,
            PepperId = pepperId,
            Salt = wrapped.Salt,
            Nonce = wrapped.Nonce,
            Ciphertext = wrapped.Ciphertext,
        };
    }
}
