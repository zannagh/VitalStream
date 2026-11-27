// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.Manifest;

/// <summary>One group's current public key in a key manifest.</summary>
/// <param name="Group">Group name from the type-group map.</param>
/// <param name="GroupEpoch">Epoch of the key, at least 1.</param>
/// <param name="PublicKey">Raw X25519 public key, 32 bytes.</param>
public sealed record ManifestGroupKey(string Group, long GroupEpoch, byte[] PublicKey)
{
    public override string ToString() => nameof(ManifestGroupKey);
}
