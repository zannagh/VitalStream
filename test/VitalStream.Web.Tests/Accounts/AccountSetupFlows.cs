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
/// manifest, anchored. There is no unlock endpoint any more: <see cref="UnlockAsync"/> puts such keys into the vault for
/// a session directly.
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

    /// <summary>An account set up with keys and a session unlocked with its passphrase.</summary>
    public static async Task<(Guid UserId, Browser Browser, string Passphrase)> UnlockedAccountAsync(IdentityHost host)
    {
        var (userId, browser, passphrase, _) = await SetUpAccountAsync(host);
        await UnlockAsync(host, userId, browser, passphrase);
        return (userId, browser, passphrase);
    }

    /// <summary>Opens the account's keys with <paramref name="passphrase"/> into the vault, for the session of <paramref name="browser"/>.</summary>
    public static async Task UnlockAsync(IdentityHost host, Guid userId, Browser browser, string passphrase = Passphrase)
    {
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        var instance = host.Factory.Services.GetRequiredService<InstanceKeys>();
        var sessionId = await SessionIdAsync(host, userId, browser);
        await using var context = host.Contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleAsync();
        var wrap = await context.KeyWraps.AsNoTracking().SingleAsync(w => w.Kind == KeyWrapKind.Passphrase && w.KeyEpoch == user.KeyEpoch);
        var groups = await context.GroupKeys.AsNoTracking().ToListAsync();
        Assert.True(RootKeyWraps.TryUnwrapWithPassphrase(
            new WrapHeader(userId, wrap.Id, wrap.KeyEpoch),
            passphrase,
            KdfPolicy.FromJson(wrap.Kdf)!,
            instance.Pepper,
            new WrappedKey(wrap.Salt, wrap.Nonce, wrap.Ciphertext),
            out var rootKey));
        var keys = UnlockedKeys.Open(rootKey, user, groups, host.Factory.Services.GetRequiredService<ManifestAnchors>());
        var ticket = vault.BeginUnlock();
        try
        {
            Assert.True(vault.Store(sessionId, userId, keys, ticket));
        }
        finally
        {
            vault.EndUnlock(ticket);
        }
    }

    /// <summary>
    /// Rotates <paramref name="group"/> with the keys the session of <paramref name="browser"/> unlocked, as revoking a
    /// leaked credential does; there is no web route for it any more. False when the session is not unlocked or the
    /// keys changed meanwhile.
    /// </summary>
    public static async Task<bool> RotateGroupAsync(IdentityHost host, Guid userId, Browser browser, TypeGroup group)
    {
        var sessionId = await SessionIdAsync(host, userId, browser);
        using var scope = host.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<KeyManifestUpdates>().RotateGroupAsync(userId, sessionId, group, CancellationToken.None);
    }

    /// <summary>What an unlock that started now would have read and opened, with its ticket.</summary>
    public static async Task<(UnlockedKeys Keys, long Ticket)> ReadOldKeysAsync(IdentityHost host, Guid userId, string passphrase)
    {
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        var instance = host.Factory.Services.GetRequiredService<InstanceKeys>();
        var ticket = vault.BeginUnlock();
        await using var context = host.Contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleAsync();
        var groups = await context.GroupKeys.AsNoTracking().ToListAsync();
        var wrap = await context.KeyWraps.AsNoTracking().SingleAsync(w => w.Kind == KeyWrapKind.Passphrase);
        Assert.True(RootKeyWraps.TryUnwrapWithPassphrase(
            new WrapHeader(userId, wrap.Id, wrap.KeyEpoch),
            passphrase,
            KdfPolicy.FromJson(wrap.Kdf)!,
            instance.Pepper,
            new WrappedKey(wrap.Salt, wrap.Nonce, wrap.Ciphertext),
            out var rootKey));
        return (UnlockedKeys.Open(rootKey, user, groups, SyntheticKeys.Anchors()), ticket);
    }

    /// <summary>Takes the keys out of the vault for every session of the account, as locking did.</summary>
    public static void Lock(IdentityHost host, Guid userId) => host.Factory.Services.GetRequiredService<KeyVault>().LockUser(userId);

    private static async Task<Guid> SessionIdAsync(IdentityHost host, Guid userId, Browser browser)
    {
        var hash = host.TokenHashes.Session(browser.Session!);
        await using var context = host.Contexts.For(userId);
        return await context.Sessions.Where(s => s.IdHash == hash).Select(s => s.Id).SingleAsync();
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
