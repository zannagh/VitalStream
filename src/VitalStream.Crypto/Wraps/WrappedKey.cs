// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.Wraps;

/// <summary>A key wrap as stored in <c>key_wraps</c>. Not secret.</summary>
/// <param name="Salt">Argon2id salt of a passphrase wrap, 16 bytes; null for recovery and credential wraps.</param>
/// <param name="Nonce">XChaCha20-Poly1305 nonce, 24 bytes.</param>
/// <param name="Ciphertext">The wrapped key followed by the 16-byte tag.</param>
public sealed record WrappedKey(byte[]? Salt, byte[] Nonce, byte[] Ciphertext)
{
    public override string ToString() => nameof(WrappedKey);
}
