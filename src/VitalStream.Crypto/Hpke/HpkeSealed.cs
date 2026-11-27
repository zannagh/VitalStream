// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.Hpke;

/// <summary>Output of a single-shot HPKE seal.</summary>
/// <param name="EncapsulatedKey">The sender's ephemeral X25519 public key (<c>enc</c>), 32 bytes.</param>
/// <param name="Ciphertext">AEAD ciphertext followed by the 16-byte tag.</param>
public sealed record HpkeSealed(byte[] EncapsulatedKey, byte[] Ciphertext)
{
    public override string ToString() => nameof(HpkeSealed);
}
