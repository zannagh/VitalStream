// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>A manifest that passed the rules, with the pin it leads to. The pin is not yet released to a caller.</summary>
internal sealed record VerifiedManifest(PhoneManifest Manifest, PhoneManifestPin Pin);
