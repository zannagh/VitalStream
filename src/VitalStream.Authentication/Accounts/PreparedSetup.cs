// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// A new account's keys, made but not saved: the root key RK (wrapped under the passphrase and the recovery code), the
/// identity key IK and one keypair per type group, sealed under RK, all in one key epoch (1, or the next after a reset). It waits in memory until the
/// user has re-typed the last group of the recovery code, so an account never has keys whose code nobody wrote down.
/// Only the last group's hash is kept; the code itself is handed out once and disposed.
/// </summary>
public sealed class PreparedSetup : IPendingKeys
{
    private readonly Key identityKey;

    private readonly byte[] queueSigningPublicKey;

    private readonly List<(TypeGroup Group, byte[] PublicKey, byte[] Sealed)> groups = [];

    private readonly List<(KeyWrapKind Kind, Guid Id, string Kdf, string? PepperId, WrappedKey Wrapped)> wraps = [];

    private LastGroupCheck? lastGroup;

    private PreparedSetup(Guid userId, int keyEpoch, Key identity, byte[] queueSigningPublic)
    {
        UserId = userId;
        KeyEpoch = keyEpoch;
        identityKey = identity;
        queueSigningPublicKey = queueSigningPublic;
        IdentityPublicKey = SigningKeys.PublicKeyBytes(identity);
    }

    public Guid UserId { get; }

    /// <summary>Gets the key epoch of the new keys: 1, or one more than before the account was reset.</summary>
    public int KeyEpoch { get; }

    public byte[] IdentityPublicKey { get; }

    public byte[] WrappedIdentityKey { get; private set; } = [];

    public int FailedConfirmations => lastGroup?.Failures ?? 0;

    /// <summary>Gets the account name the setup was started with.</summary>
    public string Name { get; private init; } = string.Empty;

    /// <summary>Gets the version of the consent text the user agreed to.</summary>
    public string ConsentVersion { get; private init; } = string.Empty;

    /// <summary>
    /// Makes the keys: Argon2id runs here, so call it through the <see cref="KdfQueue"/>. Returns the setup and the
    /// formatted recovery code, which the caller shows once and never stores or logs.
    /// </summary>
    public static (PreparedSetup Setup, string RecoveryCode) Create(
        Guid userId,
        int keyEpoch,
        string name,
        string consentVersion,
        string passphrase,
        InstanceKeys instance,
        KdfParameters kdf)
    {
        using var rootKey = RootKey.Create();
        using var code = RecoveryCode.Create();
        var setup = new PreparedSetup(userId, keyEpoch, SigningKeys.Create(), instance.QueueSigningPublicKey) { Name = name, ConsentVersion = consentVersion };
        try
        {
            setup.WrappedIdentityKey = rootKey.SealPrivateKey(setup.identityKey, RootSealSlot.Identity(userId, keyEpoch));
            setup.SealGroups(rootKey);
            setup.Wrap(rootKey, passphrase, instance.Pepper, kdf, code);
            var formatted = code.Format();
            setup.lastGroup = new LastGroupCheck(formatted);
            return (setup, formatted);
        }
        catch
        {
            setup.Dispose();
            throw;
        }
    }

    /// <summary>Whether <paramref name="typed"/> is the code's last group (see <see cref="LastGroupCheck"/>).</summary>
    public bool ConfirmLastGroup(string? typed) => lastGroup?.Matches(typed) ?? false;

    /// <summary>Signs manifest <paramref name="counter"/> of the setup's key epoch, listing every group's key.</summary>
    public byte[] SignManifest(long counter)
    {
        var listed = groups
            .Where(g => !Context.ContextData.IsContextGroup(TypeGroupNames.NameOf(g.Group)))
            .Select(g => new ManifestGroupKey(TypeGroupNames.NameOf(g.Group), 1, g.PublicKey))
            .OrderBy(g => g.Group, StringComparer.Ordinal)
            .ToList();
        var manifest = new KeyManifest(UserId, KeyEpoch, counter, IdentityPublicKey, queueSigningPublicKey, listed);
        return ManifestSigner.Sign(manifest, identityKey);
    }

    /// <summary>New entities for one save attempt (a retried attempt needs its own).</summary>
    public IEnumerable<GroupKey> GroupKeyRows() => groups.Select(g => new GroupKey
    {
        UserId = UserId,
        Group = g.Group,
        GroupEpoch = 1,
        PublicKey = g.PublicKey,
        WrappedPrivateKey = g.Sealed,
    });

    public IEnumerable<KeyWrap> KeyWrapRows() => wraps.Select(w => new KeyWrap
    {
        Id = w.Id,
        UserId = UserId,
        Kind = w.Kind,
        KeyEpoch = KeyEpoch,
        Kdf = w.Kdf,
        PepperId = w.PepperId,
        Salt = w.Wrapped.Salt,
        Nonce = w.Wrapped.Nonce,
        Ciphertext = w.Wrapped.Ciphertext,
    });

    public void Dispose() => identityKey.Dispose();

    public override string ToString() => nameof(PreparedSetup);

    private void SealGroups(RootKey rootKey)
    {
        foreach (var group in Enum.GetValues<TypeGroup>())
        {
            using var key = GroupKeys.Create();
            var slot = RootSealSlot.Group(UserId, KeyEpoch, TypeGroupNames.NameOf(group), 1);
            groups.Add((group, GroupKeys.PublicKeyBytes(key), rootKey.SealPrivateKey(key, slot)));
        }
    }

    private void Wrap(RootKey rootKey, string passphrase, Pepper pepper, KdfParameters kdf, RecoveryCode code)
    {
        var passphraseId = Guid.NewGuid();
        var passphraseWrap = RootKeyWraps.WrapWithPassphrase(rootKey, new WrapHeader(UserId, passphraseId, KeyEpoch), passphrase, pepper, kdf);
        wraps.Add((KeyWrapKind.Passphrase, passphraseId, KdfPolicy.ToJson(kdf), pepper.Id, passphraseWrap));

        var recoveryId = Guid.NewGuid();
        var recoveryWrap = RootKeyWraps.WrapWithRecoveryCode(rootKey, new WrapHeader(UserId, recoveryId, KeyEpoch), code);
        wraps.Add((KeyWrapKind.Recovery, recoveryId, KdfPolicy.RecoveryJson, null, recoveryWrap));
    }
}
