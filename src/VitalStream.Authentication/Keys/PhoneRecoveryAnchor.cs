// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>A recovery waiting its 24 hours, as the anchor file holds it: the change 4's SHA-256 in hex, and when it was asked.</summary>
public sealed record PhoneRecoveryAnchor(string ManifestHash, DateTimeOffset RequestedAt)
{
    public override string ToString() => nameof(PhoneRecoveryAnchor);
}
