// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>A verified phone-signed manifest and what to do with it.</summary>
public sealed class PhoneManifestCheck
{
    internal PhoneManifestCheck(PhoneManifest manifest, PhoneManifestPin pin, ManifestOutcome outcome)
    {
        Manifest = manifest;
        Outcome = outcome;
        if (outcome == ManifestOutcome.NeedsConfirmation)
        {
            PendingPin = new PendingPhoneManifestPin(pin);
        }
        else
        {
            Pin = pin;
        }
    }

    public PhoneManifest Manifest { get; }

    public ManifestOutcome Outcome { get; }

    /// <summary>Gets the pin to store now; null while the owner must confirm.</summary>
    public PhoneManifestPin? Pin { get; }

    /// <summary>Gets the held-back pin; set only for <see cref="ManifestOutcome.NeedsConfirmation"/>.</summary>
    public PendingPhoneManifestPin? PendingPin { get; }

    public override string ToString() => nameof(PhoneManifestCheck);
}
