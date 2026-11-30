// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Which manifest the anchor takes as the account's next one. An account without anchored manifests takes any (its
/// first setup). Otherwise the manifest must follow one already anchored (committed or proposed) the way a phone checks
/// it against its pin (<see cref="ManifestVerifier.Verify"/>): the same identity key with a higher counter and the same
/// key epoch, or a new identity key cross-signed by the anchored one in the next key epoch. The one exception is a reset
/// that was carried out after its delay (<see cref="AnchorEntry.Allowance"/>, unexpired): then a new identity key
/// without a cross-signature, in a later key epoch, is taken. An anchored manifest whose identity key is not recorded
/// yet takes nothing but that exception, so it fails closed until the key is filled in from a matching stored manifest.
/// </summary>
internal static class AnchorRules
{
    public static bool MayAnchor(AnchorEntry? entry, Guid userId, byte[] signedManifest, DateTimeOffset now)
    {
        var anchored = entry is null ? [] : (entry.Committed is null ? entry.Pending : [entry.Committed, .. entry.Pending]);
        if (anchored.Count == 0)
        {
            return true;
        }

        foreach (var pin in anchored.Where(a => a.IdentityKey is not null))
        {
            try
            {
                ManifestVerifier.Verify(signedManifest, new ManifestPin(userId, pin.IdentityKey!, pin.KeyEpoch, pin.Counter, pin.Hash), now);
                return true;
            }
            catch (CryptographicException)
            {
                // Try the next anchored manifest.
            }
        }

        if (entry?.Allowance is not { } allowance || allowance.ExpiresAt <= now)
        {
            return false;
        }

        var manifest = ManifestSigner.Decode(signedManifest);
        return manifest.UserId == userId && manifest.PreviousIdentityPublicKey is null && manifest.KeyEpoch > anchored.Max(a => a.KeyEpoch);
    }

    /// <summary>Whether a confirmed manifest moved the account to an identity key other than the one committed before.</summary>
    public static bool ChangesIdentity(ManifestAnchor? before, ManifestAnchor after) =>
        before?.IdentityKey is null || after.IdentityKey is null || !before.IdentityKey.AsSpan().SequenceEqual(after.IdentityKey);
}
