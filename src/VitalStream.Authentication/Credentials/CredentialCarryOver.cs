// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Moves the account's live API credentials into the next key epoch of a full rotation or a recovery, which have both
/// the old root key (the unlocked keys) and the new one. For each credential: its row's integrity tag must
/// hold, its access key must open from the copy sealed under the old root key, and each of its group wraps must open to
/// exactly the key stored for that group and epoch, with the newest epoch of each of its groups among them. Then the
/// access key is sealed again under the new root key, every wrap it held is made again under the new epoch, and the
/// new key epoch of each of its groups is wrapped too: the credential reads what it read, nothing more, and its secret
/// is not needed (the wrap of the access key under the secret keeps its own epoch, see <see cref="ApiCredential.AccessWrapEpoch"/>).
/// A credential that fails any check is left behind (stale) and named in the result; one bad row never stops the
/// rotation.
/// </summary>
public static class CredentialCarryOver
{
    /// <summary>The carried credentials and the ids of the live ones that were left behind.</summary>
    public static (List<CarriedCredential> Carried, List<Guid> Left) Carry(
        CarryInput input,
        UnlockedKeys current,
        RootKey newRoot,
        int newEpoch,
        IReadOnlyDictionary<TypeGroup, (int Epoch, Key Key)> fresh)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(current);
        var carried = new List<CarriedCredential>();
        var left = new List<Guid>();
        foreach (var credential in input.Credentials)
        {
            var held = input.Wraps.Where(w => w.Kind == KeyWrapKind.Credential && w.CredentialId == credential.Id).ToList();
            if (TryCarry(input.Integrity, credential, held, current, newRoot, newEpoch, fresh) is { } moved)
            {
                carried.Add(moved);
            }
            else
            {
                left.Add(credential.Id);
            }
        }

        return (carried, left);
    }

    private static CarriedCredential? TryCarry(
        CredentialIntegrity integrity,
        ApiCredential credential,
        List<KeyWrap> held,
        UnlockedKeys current,
        RootKey newRoot,
        int newEpoch,
        IReadOnlyDictionary<TypeGroup, (int Epoch, Key Key)> fresh)
    {
        if (!integrity.Verify(credential) || credential.SealedAccessKey is null || credential.RowMac is null || !HoldsNewestEpochs(held, current))
        {
            return null;
        }

        try
        {
            using var access = CredentialAccessKey.OpenWithRootKey(current.RootKey, CredentialKeyRows.AccessSlot(credential), credential.SealedAccessKey);
            var moved = Moved(credential, newEpoch);
            var wraps = new List<KeyWrap>();
            foreach (var wrap in held)
            {
                using var opened = CredentialKeyRows.OpenGroupWrap(access, wrap);
                if (StoredKey(opened, wrap, current) is not { } stored)
                {
                    return null;
                }

                wraps.Add(CredentialKeyRows.GroupWrap(access, moved, wrap.Group!.Value, wrap.GroupEpoch!.Value, stored));
            }

            foreach (var group in held.Select(w => w.Group!.Value).Distinct())
            {
                wraps.Add(CredentialKeyRows.GroupWrap(access, moved, group, fresh[group].Epoch, fresh[group].Key));
            }

            moved.SealedAccessKey = access.SealWithRootKey(newRoot, CredentialKeyRows.AccessSlot(moved));
            var tag = integrity.Tag(moved);
            return new CarriedCredential(credential.Id, credential.RowMac, newEpoch, moved.SealedAccessKey, tag, wraps);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    // A credential that missed a rotation of one of its groups (its key material did not open then) is not given a
    // hole-ridden key set to carry on with.
    private static bool HoldsNewestEpochs(List<KeyWrap> held, UnlockedKeys current) =>
        held.All(w => w.Group is not null && w.GroupEpoch is not null)
        && held.GroupBy(w => w.Group!.Value).All(g =>
            g.Max(w => w.GroupEpoch!.Value) == current.AllGroupKeys.Keys.Where(k => k.Group == g.Key).Select(k => k.Epoch).DefaultIfEmpty(-1).Max());

    // The key the account stores for the wrap's group and epoch, if the wrap opens to exactly that one. That key is made
    // again into the new wrap, since a key opened from a wrap is not exportable.
    private static Key? StoredKey(Key opened, KeyWrap wrap, UnlockedKeys current) =>
        current.AllGroupKeys.TryGetValue((wrap.Group!.Value, wrap.GroupEpoch!.Value), out var stored)
        && CryptographicOperations.FixedTimeEquals(GroupKeys.PublicKeyBytes(opened), GroupKeys.PublicKeyBytes(stored))
            ? stored
            : null;

    // The row as it will be: only what the tag and the slots read.
    private static ApiCredential Moved(ApiCredential c, int newEpoch) => new()
    {
        Id = c.Id, UserId = c.UserId, Name = c.Name, Verifier = c.Verifier, Scopes = c.Scopes, KeyEpoch = newEpoch,
        AccessWrapEpoch = c.AccessWrapEpoch, ExpiresAt = c.ExpiresAt,
    };
}
