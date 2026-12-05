// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>
/// Applies phone-signed manifests, in the order sent, to an account's pin with the shared verifier: each one must follow
/// the one before (next counter, its hash, the same identity key or a change the old key signed). A manifest the server
/// already stores, byte for byte, is skipped, so a phone may send the same bytes again; any other manifest at a known
/// counter is refused (<see cref="PhoneManifestRefusal.Rollback"/>), and so is a second genesis. A time correction is
/// refused here; correction runs are checked as a whole. Without a pin, the first manifest must be the account's genesis.
/// </summary>
public static class PhoneManifestChain
{
    /// <summary>The manifests to store, oldest first, and the pin after the last of them (unchanged when none is new).</summary>
    /// <exception cref="PhoneManifestException">A manifest is refused; nothing of the request may be stored.</exception>
    public static (IReadOnlyList<byte[]> Added, PhoneManifestPin? Pin) Apply(
        Guid userId,
        PhoneManifestPin? pin,
        IReadOnlyList<byte[]> manifests,
        IReadOnlySet<string> stored,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(manifests);
        ArgumentNullException.ThrowIfNull(stored);
        var added = new List<byte[]>();
        foreach (var signed in manifests)
        {
            var hash = SHA256.HashData(signed);
            if (stored.Contains(Convert.ToHexStringLower(hash)) || (pin is not null && hash.AsSpan().SequenceEqual(pin.ManifestHash)))
            {
                continue;
            }

            var check = pin is null ? PhoneManifestVerifier.VerifyGenesis(signed, userId, now) : PhoneManifestVerifier.Verify(signed, pin, now);

            // The phone signs a change only after its owner agreed, so its own signature carries that agreement here.
            pin = check.Pin ?? check.PendingPin!.ConfirmedByOwner();
            added.Add(signed);
        }

        return (added, pin);
    }
}
