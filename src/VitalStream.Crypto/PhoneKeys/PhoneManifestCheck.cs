// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// A verified manifest and the pin that goes with it. While <paramref name="Outcome"/> is
/// <see cref="ManifestOutcome.NeedsConfirmation"/>, the pin must not be stored before the owner confirmed.
/// </summary>
public sealed record PhoneManifestCheck(PhoneManifest Manifest, PhoneManifestPin Pin, ManifestOutcome Outcome)
{
    public override string ToString() => nameof(PhoneManifestCheck);
}
