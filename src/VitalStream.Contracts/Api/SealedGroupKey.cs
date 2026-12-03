// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>One epoch of a group's key, sealed to the receiver's public key.</summary>
public sealed record SealedGroupKey(Guid WrapId, string Group, int GroupEpoch, byte[] Enc, byte[] Ciphertext)
{
    public override string ToString() => nameof(SealedGroupKey);
}
