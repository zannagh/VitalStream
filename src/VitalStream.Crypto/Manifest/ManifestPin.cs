// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.Manifest;

/// <summary>What a phone keeps from the last manifest it accepted. Not secret.</summary>
/// <param name="UserId">The account the phone is paired with.</param>
/// <param name="IdentityPublicKey">The pinned identity key.</param>
/// <param name="KeyEpoch">Key epoch of the last accepted manifest.</param>
/// <param name="Counter">Counter of the last accepted manifest.</param>
/// <param name="ManifestHash">SHA-256 of the last accepted signed manifest, to catch two different manifests with one counter.</param>
public sealed record ManifestPin(Guid UserId, byte[] IdentityPublicKey, long KeyEpoch, long Counter, byte[] ManifestHash)
{
    public override string ToString() => nameof(ManifestPin);
}
