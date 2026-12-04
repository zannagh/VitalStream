// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// What an account's manifests have listed so far: the phone, the newest key of each group and the hash of every public
/// key ever seen. A key that was replaced or left out never comes back, in any role.
/// </summary>
internal sealed record KeyHistory(ManifestPhone? Phone, IReadOnlyList<GroupKeyMark> Groups, IReadOnlySet<string> UsedKeys)
{
    public static KeyHistory Empty { get; } = new(null, [], new HashSet<string>(StringComparer.Ordinal));

    public static KeyHistory Of(PhoneManifestPin pin) => new(pin.Phone, pin.Groups, pin.UsedKeys);

    /// <summary>What the last manifest in the server-key format tells.</summary>
    public static KeyHistory Of(KeyManifest old)
    {
        var keys = new List<byte[]> { old.IdentityPublicKey, old.QueueSigningPublicKey };
        keys.AddRange(old.Groups.Select(g => g.PublicKey));
        if (old.PreviousIdentityPublicKey is not null)
        {
            keys.Add(old.PreviousIdentityPublicKey);
        }

        return new KeyHistory(
            null,
            [.. old.Groups.Select(g => new GroupKeyMark(g.Group, g.GroupEpoch, g.PublicKey, old.KeyEpoch))],
            new HashSet<string>(keys.Select(Hash), StringComparer.Ordinal));
    }

    /// <summary>Checks the manifest's keys against this history and returns the history with them added.</summary>
    /// <exception cref="PhoneManifestException">The phone changed, or a key or epoch goes back.</exception>
    public KeyHistory Advance(PhoneManifest manifest)
    {
        CheckPhone(manifest);
        var marks = Groups.ToDictionary(m => m.Group, StringComparer.Ordinal);
        foreach (var group in manifest.Groups)
        {
            CheckGroup(marks.GetValueOrDefault(group.Group), group, manifest.KeyEpoch);
            marks[group.Group] = new GroupKeyMark(group.Group, group.GroupEpoch, group.PublicKey, manifest.KeyEpoch);
        }

        var used = new HashSet<string>(UsedKeys, StringComparer.Ordinal);
        used.UnionWith(KeysOf(manifest).Select(Hash));
        return new KeyHistory(manifest.Phones[0], [.. marks.Values.OrderBy(m => m.Group, StringComparer.Ordinal)], used);
    }

    private static IEnumerable<byte[]> KeysOf(PhoneManifest manifest)
    {
        var keys = manifest.Groups.Select(g => g.PublicKey)
            .Append(manifest.IdentityPublicKey)
            .Append(manifest.Phones[0].SealingPublicKey)
            .Append(manifest.Phones[0].UploadPublicKey);
        return manifest.ChangesIdentity ? keys.Append(manifest.PreviousIdentityPublicKey) : keys;
    }

    private static string Hash(byte[] key) => Convert.ToHexStringLower(SHA256.HashData(key));

    private void CheckPhone(PhoneManifest manifest)
    {
        var listed = manifest.Phones[0];
        if (Phone is null || manifest.ChangesIdentity)
        {
            RequireUnused(manifest.IdentityPublicKey);
            RequireUnused(listed.SealingPublicKey);
            RequireUnused(listed.UploadPublicKey);
        }
        else if (listed.PhoneId != Phone.PhoneId
            || !listed.SealingPublicKey.AsSpan().SequenceEqual(Phone.SealingPublicKey)
            || !listed.UploadPublicKey.AsSpan().SequenceEqual(Phone.UploadPublicKey))
        {
            throw new PhoneManifestException(PhoneManifestRefusal.PhoneChanged);
        }
    }

    /// <summary>A group keeps its key only within one key epoch; otherwise it needs a higher epoch and an unused key.</summary>
    private void CheckGroup(GroupKeyMark? mark, ManifestGroupKey listed, long keyEpoch)
    {
        if (mark is not null && mark.KeyEpoch == keyEpoch && mark.GroupEpoch == listed.GroupEpoch
            && mark.PublicKey.AsSpan().SequenceEqual(listed.PublicKey))
        {
            return;
        }

        if (mark is not null && listed.GroupEpoch <= mark.GroupEpoch)
        {
            throw new PhoneManifestException(PhoneManifestRefusal.GroupRollback);
        }

        RequireUnused(listed.PublicKey);
    }

    private void RequireUnused(byte[] key)
    {
        if (UsedKeys.Contains(Hash(key)))
        {
            throw new PhoneManifestException(PhoneManifestRefusal.KeyReuse);
        }
    }
}
