// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>
/// Applies phone-signed manifests, in the order sent, to an account's pin with the shared verifier: each one must follow
/// the one before (next counter, its hash, the same identity key or a change the old key signed). A manifest the server
/// already stores, byte for byte, is skipped, so a phone may send the same bytes again; any other manifest at a known
/// counter is refused (<see cref="PhoneManifestRefusal.Rollback"/>), and so is a second genesis. Without a pin, the first
/// manifest must be the account's genesis. When the new manifests end with a time correction, they are one correction
/// run and checked as a whole (<see cref="PhoneManifestCorrections"/>): the future-dated manifests are taken only with the
/// correction that repairs them, and a correction anywhere else is refused.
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
        var fresh = manifests.Where(m => !stored.Contains(Convert.ToHexStringLower(SHA256.HashData(m)))).ToList();
        if (fresh.Count > 0 && PhoneManifestCorrections.IsCorrection(fresh[^1]))
        {
            // The phone signs a correction only after its owner saw the whole run and agreed.
            var run = pin is null ? PhoneManifestCorrections.VerifyGenesis(fresh, userId, now) : PhoneManifestCorrections.Verify(fresh, pin, now);
            return (fresh, run.PendingPin.ConfirmedByOwner());
        }

        var added = new List<byte[]>();
        foreach (var signed in fresh)
        {
            if (pin is not null && SHA256.HashData(signed).AsSpan().SequenceEqual(pin.ManifestHash))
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
