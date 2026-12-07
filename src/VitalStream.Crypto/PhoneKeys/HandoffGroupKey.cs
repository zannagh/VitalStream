// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>One group key of one epoch in the server's key handoff: the raw X25519 private key.</summary>
public sealed record HandoffGroupKey(string Group, long GroupEpoch, byte[] PrivateKey)
{
    public override string ToString() => nameof(HandoffGroupKey);
}
