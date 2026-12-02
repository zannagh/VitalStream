// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// A full rotation, made in memory: a new root key, a new identity key in the next key epoch (cross-signed by the
/// current one), a new key epoch for every group, every existing group key sealed again under the new root key (so data
/// sealed to them stays readable), and new passphrase and recovery wraps. Used for a suspected leak (for cause: phones
/// ask their owner before following) and for recovery with the recovery code. Saved only after the new code's last group
/// is re-typed; until then nothing changes and the old keys keep working.
/// </summary>
public sealed class PreparedRotation : IPendingKeys
{
    private readonly List<GroupKey> resealed = [];

    private readonly List<GroupKey> added = [];

    private readonly List<KeyWrap> wraps = [];

    private readonly Dictionary<TypeGroup, (int Epoch, Key Key)> fresh = [];

    private RootKey? rootKey;

    private Key? identityKey;

    private LastGroupCheck? lastGroup;

    private PreparedRotation(User user, bool forCause, NoticeKind notice)
    {
        UserId = user.Id;
        OldKeyEpoch = user.KeyEpoch;
        OldIdentityPublicKey = user.IdentityPublicKey!;
        KeyEpoch = user.KeyEpoch + 1;
        ForCause = forCause;
        Notice = notice;
    }

    public Guid UserId { get; }

    public int OldKeyEpoch { get; }

    public byte[] OldIdentityPublicKey { get; }

    public int KeyEpoch { get; }

    public byte[] IdentityPublicKey { get; private set; } = [];

    public byte[] WrappedIdentityKey { get; private set; } = [];

    public bool ForCause { get; }

    /// <summary>Gets the notice the save writes: keys rotated, or recovery used.</summary>
    public NoticeKind Notice { get; }

    public int FailedConfirmations => lastGroup?.Failures ?? 0;

    /// <summary>Gets the API credentials moved into the new key epoch (their rows and wraps to replace).</summary>
    public IReadOnlyList<CarriedCredential> Carried { get; private set; } = [];

    /// <summary>Gets the live API credentials that could not be moved; they stay behind in the old epoch (stale).</summary>
    public IReadOnlyList<Guid> LeftBehind { get; private set; } = [];

    /// <summary>Gets the existing group keys, sealed again under the new root key: the rows to update.</summary>
    public IReadOnlyList<GroupKey> Resealed => resealed;

    private byte[] CrossSignature { get; set; } = [];

    /// <summary>
    /// Makes the new keys from <paramref name="current"/> (the unlocked keys of the session, or those the recovery code
    /// opened). Argon2id runs here, so call it through the <see cref="KdfQueue"/>. Returns the rotation and the new
    /// recovery code, which the caller shows once and never stores or logs. With <paramref name="carry"/>, the live API
    /// credentials are moved into the new epoch (see <see cref="CredentialCarryOver"/>); without it they stay behind.
    /// </summary>
    public static (PreparedRotation Rotation, string RecoveryCode) Create(
        User user,
        UnlockedKeys current,
        string passphrase,
        Pepper pepper,
        KdfParameters kdf,
        bool forCause,
        NoticeKind notice,
        CarryInput? carry = null)
    {
        var rotation = new PreparedRotation(user, forCause, notice);
        try
        {
            rotation.rootKey = RootKey.Create();
            rotation.identityKey = SigningKeys.Create();
            rotation.IdentityPublicKey = SigningKeys.PublicKeyBytes(rotation.identityKey);
            rotation.WrappedIdentityKey = rotation.rootKey.SealPrivateKey(rotation.identityKey, RootSealSlot.Identity(user.Id, rotation.KeyEpoch));
            rotation.SealGroups(current);
            if (carry is not null)
            {
                var (carried, left) = CredentialCarryOver.Carry(carry, current, rotation.rootKey, rotation.KeyEpoch, rotation.fresh);
                (rotation.Carried, rotation.LeftBehind) = (carried, left);
            }

            rotation.CrossSignature = ManifestSigner.CrossSign(current.IdentityKey!, user.Id, rotation.IdentityPublicKey, rotation.KeyEpoch, forCause);
            var code = rotation.Wrap(passphrase, pepper, kdf);
            rotation.lastGroup = new LastGroupCheck(code);
            return (rotation, code);
        }
        catch
        {
            rotation.Dispose();
            throw;
        }
    }

    public bool ConfirmLastGroup(string? typed) => lastGroup?.Matches(typed) ?? false;

    /// <summary>Signs the first manifest of the new key epoch, cross-signed by the old identity key.</summary>
    public byte[] SignManifest(long counter, byte[] queueSigningPublicKey)
    {
        var groups = added
            .Select(g => new ManifestGroupKey(TypeGroupNames.NameOf(g.Group), g.GroupEpoch, g.PublicKey))
            .OrderBy(g => g.Group, StringComparer.Ordinal)
            .ToList();
        var manifest = new KeyManifest(UserId, KeyEpoch, counter, IdentityPublicKey, queueSigningPublicKey, groups, OldIdentityPublicKey, CrossSignature, ForCause);
        return ManifestSigner.Sign(manifest, identityKey!);
    }

    /// <summary>New rows for one save attempt: the new group key epochs.</summary>
    public IEnumerable<GroupKey> AddedRows() => added.Select(g => new GroupKey
    {
        UserId = g.UserId, Group = g.Group, GroupEpoch = g.GroupEpoch, PublicKey = g.PublicKey, WrappedPrivateKey = g.WrappedPrivateKey,
    });

    /// <summary>New rows for one save attempt: the passphrase and recovery wraps of the new root key.</summary>
    public IEnumerable<KeyWrap> WrapRows() => wraps.Select(w => new KeyWrap
    {
        Id = w.Id, UserId = w.UserId, Kind = w.Kind, KeyEpoch = w.KeyEpoch, Kdf = w.Kdf, PepperId = w.PepperId,
        Salt = w.Salt, Nonce = w.Nonce, Ciphertext = w.Ciphertext,
    });

    /// <summary>Hands the new root key over once the rotation is saved; the caller then owns it.</summary>
    public RootKey TakeRootKey()
    {
        var taken = rootKey ?? throw new InvalidOperationException("The root key was already taken.");
        rootKey = null;
        return taken;
    }

    public void Dispose()
    {
        rootKey?.Dispose();
        identityKey?.Dispose();
        foreach (var (_, key) in fresh.Values)
        {
            key.Dispose();
        }
    }

    public override string ToString() => nameof(PreparedRotation);

    private void SealGroups(UnlockedKeys current)
    {
        foreach (var ((group, epoch), key) in current.AllGroupKeys)
        {
            var slot = RootSealSlot.Group(UserId, KeyEpoch, TypeGroupNames.NameOf(group), epoch);
            resealed.Add(new GroupKey { UserId = UserId, Group = group, GroupEpoch = epoch, PublicKey = GroupKeys.PublicKeyBytes(key), WrappedPrivateKey = rootKey!.SealPrivateKey(key, slot) });
        }

        foreach (var group in Enum.GetValues<TypeGroup>())
        {
            var epoch = current.AllGroupKeys.Keys.Where(k => k.Group == group).Select(k => k.Epoch).DefaultIfEmpty(0).Max() + 1;
            var key = GroupKeys.Create();
            fresh[group] = (epoch, key);
            var slot = RootSealSlot.Group(UserId, KeyEpoch, TypeGroupNames.NameOf(group), epoch);
            added.Add(new GroupKey { UserId = UserId, Group = group, GroupEpoch = epoch, PublicKey = GroupKeys.PublicKeyBytes(key), WrappedPrivateKey = rootKey!.SealPrivateKey(key, slot) });
        }
    }

    private string Wrap(string passphrase, Pepper pepper, KdfParameters kdf)
    {
        var passphraseId = Guid.NewGuid();
        var passphraseWrap = RootKeyWraps.WrapWithPassphrase(rootKey!, new WrapHeader(UserId, passphraseId, KeyEpoch), passphrase, pepper, kdf);
        wraps.Add(Row(KeyWrapKind.Passphrase, passphraseId, KdfPolicy.ToJson(kdf), pepper.Id, passphraseWrap));

        using var code = RecoveryCode.Create();
        var recoveryId = Guid.NewGuid();
        var recoveryWrap = RootKeyWraps.WrapWithRecoveryCode(rootKey!, new WrapHeader(UserId, recoveryId, KeyEpoch), code);
        wraps.Add(Row(KeyWrapKind.Recovery, recoveryId, KdfPolicy.RecoveryJson, null, recoveryWrap));
        return code.Format();
    }

    private KeyWrap Row(KeyWrapKind kind, Guid id, string kdf, string? pepperId, WrappedKey wrapped) => new()
    {
        Id = id, UserId = UserId, Kind = kind, KeyEpoch = KeyEpoch, Kdf = kdf, PepperId = pepperId,
        Salt = wrapped.Salt, Nonce = wrapped.Nonce, Ciphertext = wrapped.Ciphertext,
    };
}
