// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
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
/// identity key IK and one keypair per type group, sealed under RK, all in key epoch 1. It waits in memory until the
/// user has re-typed the last group of the recovery code, so an account never has keys whose code nobody wrote down.
/// Only the last group's hash is kept; the code itself is handed out once and disposed.
/// </summary>
public sealed class PreparedSetup : IDisposable
{
    public const int KeyEpoch = 1;

    private readonly Key identityKey;

    private readonly byte[] queueSigningPublicKey;

    private readonly List<(TypeGroup Group, byte[] PublicKey, byte[] Sealed)> groups = [];

    private readonly List<(KeyWrapKind Kind, Guid Id, string Kdf, string? PepperId, WrappedKey Wrapped)> wraps = [];

    private byte[] lastGroupHash = [];

    private PreparedSetup(Guid userId, Key identity, byte[] queueSigningPublic)
    {
        UserId = userId;
        identityKey = identity;
        queueSigningPublicKey = queueSigningPublic;
        IdentityPublicKey = SigningKeys.PublicKeyBytes(identity);
    }

    public Guid UserId { get; }

    public byte[] IdentityPublicKey { get; }

    public byte[] WrappedIdentityKey { get; private set; } = [];

    /// <summary>Gets the wrong confirmations so far; the caller drops the setup after a few.</summary>
    public int FailedConfirmations { get; private set; }

    /// <summary>
    /// Makes the keys: Argon2id runs here, so call it through the <see cref="KdfQueue"/>. Returns the setup and the
    /// formatted recovery code, which the caller shows once and never stores or logs.
    /// </summary>
    public static (PreparedSetup Setup, string RecoveryCode) Create(Guid userId, string passphrase, InstanceKeys instance, KdfParameters kdf)
    {
        using var rootKey = RootKey.Create();
        using var code = RecoveryCode.Create();
        var setup = new PreparedSetup(userId, SigningKeys.Create(), instance.QueueSigningPublicKey);
        try
        {
            setup.WrappedIdentityKey = rootKey.SealPrivateKey(setup.identityKey, RootSealSlot.Identity(userId, KeyEpoch));
            setup.SealGroups(rootKey);
            setup.Wrap(rootKey, passphrase, instance.Pepper, kdf, code);
            var formatted = code.Format();
            setup.lastGroupHash = SHA256.HashData(Encoding.ASCII.GetBytes(formatted[(formatted.LastIndexOf('-') + 1)..]));
            return (setup, formatted);
        }
        catch
        {
            setup.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Whether <paramref name="typed"/> is the code's last group. As when the code is parsed, case and surrounding
    /// spaces do not matter, and O, I and L read as 0, 1 and 1.
    /// </summary>
    public bool ConfirmLastGroup(string? typed)
    {
        var normalized = (typed ?? string.Empty).Trim().ToUpperInvariant().Replace('O', '0').Replace('I', '1').Replace('L', '1');
        var matches = CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)), lastGroupHash);
        FailedConfirmations += matches ? 0 : 1;
        return matches;
    }

    /// <summary>Signs manifest <paramref name="counter"/> of key epoch 1, listing every group's key.</summary>
    public byte[] SignManifest(long counter)
    {
        var listed = groups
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
