// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>
/// Applies phone-signed manifests, in the order sent, to an account's pin with the shared verifier. A manifest the server
/// already stores, byte for byte, is skipped, so a phone may send the same bytes again. The new ones are split exactly as
/// the phone splits its waiting list (<see cref="PhoneManifestSegments"/>): each time correction is checked as a whole
/// with the future-dated manifests since the previous correction (<see cref="PhoneManifestCorrections"/>), every other
/// manifest on its own against the pin before it (next counter, its hash, the same identity key or a change the old key
/// signed). Any other manifest at a known counter is refused (<see cref="PhoneManifestRefusal.Rollback"/>), and so is a
/// second genesis. Without a pin, the first segment must start with the account's genesis.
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
        var added = new List<byte[]>();
        foreach (var segment in PhoneManifestSegments.Split(fresh))
        {
            if (PhoneManifestCorrections.IsCorrection(segment[^1]))
            {
                // The phone signs a correction only after its owner saw the whole run and agreed.
                var run = pin is null ? PhoneManifestCorrections.VerifyGenesis(segment, userId, now) : PhoneManifestCorrections.Verify(segment, pin, now);
                pin = run.PendingPin.ConfirmedByOwner();
                added.AddRange(segment);
                continue;
            }

            var signed = segment[0];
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
