// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.Manifest;

/// <summary>An accepted manifest and the pin to store in place of the old one.</summary>
/// <param name="Manifest">The verified manifest. Its queue-signing key is the one to check write-queue items against.</param>
/// <param name="Pin">The new pin; for <see cref="ManifestOutcome.NeedsConfirmation"/>, store it only after the owner confirms.</param>
/// <param name="Outcome">What the phone does next.</param>
public sealed record ManifestCheck(KeyManifest Manifest, ManifestPin Pin, ManifestOutcome Outcome)
{
    public override string ToString() => nameof(ManifestCheck);
}
