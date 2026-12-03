// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>The structural rules of a phone-signed manifest, the same when signing and when parsing.</summary>
internal static class PhoneManifestRules
{
    public static void Validate(PhoneManifest manifest)
    {
        if (!HasValidNumbers(manifest)
            || !HasValidChange(manifest)
            || !PublicKeyRules.IsAcceptableEd25519(manifest.IdentityPublicKey)
            || !HasValidPhone(manifest)
            || !HasValidGroups(manifest)
            || !HasValidGrants(manifest)
            || !KeysAreDistinct(manifest))
        {
            throw new PhoneManifestException(PhoneManifestRefusal.Malformed);
        }
    }

    private static bool HasValidNumbers(PhoneManifest manifest) =>
        manifest.KeyEpoch >= 1 && manifest.Counter >= 1 && manifest.SignedAtMs >= 1 && Enum.IsDefined(manifest.Change);

    private static bool HasValidChange(PhoneManifest manifest)
    {
        var hashSize = manifest.Change == KeyChange.Genesis ? 0 : SHA256.HashSizeInBytes;
        if (manifest.PreviousHash.Length != hashSize)
        {
            return false;
        }

        if (manifest.ChangesIdentity)
        {
            return manifest.KeyEpoch >= 2
                && PublicKeyRules.IsAcceptableEd25519(manifest.PreviousIdentityPublicKey)
                && manifest.PreviousIdentitySignature.Length == SigningKeys.SignatureSize;
        }

        return manifest.PreviousIdentityPublicKey.Length == 0
            && manifest.PreviousIdentitySignature.Length == 0
            && (manifest.Change != KeyChange.Genesis || (manifest.KeyEpoch == 1 && manifest.Counter == 1));
    }

    /// <summary>Exactly one phone: a second one is not planned, so a list of two is refused until there are rules for it.</summary>
    private static bool HasValidPhone(PhoneManifest manifest) =>
        manifest.Phones.Count == 1
        && manifest.Phones[0].PhoneId == manifest.SigningPhoneId
        && PublicKeyRules.IsAcceptableX25519(manifest.Phones[0].SealingPublicKey)
        && PublicKeyRules.IsAcceptableEd25519(manifest.Phones[0].UploadPublicKey);

    private static bool HasValidGroups(PhoneManifest manifest)
    {
        string? previous = null;
        foreach (var group in manifest.Groups)
        {
            if (!Vs1TypeGroups.Groups.Contains(group.Group)
                || (previous is not null && string.CompareOrdinal(previous, group.Group) >= 0)
                || group.GroupEpoch < 1
                || !PublicKeyRules.IsAcceptableX25519(group.PublicKey))
            {
                return false;
            }

            previous = group.Group;
        }

        return true;
    }

    private static bool HasValidGrants(PhoneManifest manifest)
    {
        byte[]? previous = null;
        foreach (var grant in manifest.Grants)
        {
            var id = grant.GrantId.ToByteArray(bigEndian: true);
            if (grant.Hash.Length != SHA256.HashSizeInBytes || (previous is not null && previous.AsSpan().SequenceCompareTo(id) >= 0))
            {
                return false;
            }

            previous = id;
        }

        return manifest.Grants.Count <= PhoneManifest.MaxGrants && AreDistinct(manifest.Grants.Select(g => g.Hash));
    }

    /// <summary>No key serves two roles, so a signature or a seal made for one role cannot count for another.</summary>
    private static bool KeysAreDistinct(PhoneManifest manifest)
    {
        var signing = new List<byte[]> { manifest.IdentityPublicKey, manifest.Phones[0].UploadPublicKey };
        if (manifest.ChangesIdentity)
        {
            signing.Add(manifest.PreviousIdentityPublicKey);
        }

        return AreDistinct(signing)
            && AreDistinct(manifest.Groups.Select(g => g.PublicKey).Append(manifest.Phones[0].SealingPublicKey));
    }

    private static bool AreDistinct(IEnumerable<byte[]> values)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return values.All(value => seen.Add(Convert.ToHexString(value)));
    }
}
