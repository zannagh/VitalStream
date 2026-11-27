// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>The root key or a group private key, wrapped for a passphrase, recovery code or API credential.</summary>
public sealed class KeyWrap
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public KeyWrapKind Kind { get; set; }

    /// <summary>The wrapped group, or null when the wrap holds the root key.</summary>
    public TypeGroup? Group { get; set; }

    /// <summary>Epoch of the wrapped group key; set exactly when <see cref="Group"/> is.</summary>
    public int? GroupEpoch { get; set; }

    public Guid? CredentialId { get; set; }

    public int KeyEpoch { get; set; }

    /// <summary>Key derivation parameters as a JSON object.</summary>
    public required string Kdf { get; set; }

    public string? PepperId { get; set; }

    public byte[]? Salt { get; set; }

    public required byte[] Nonce { get; set; }

    public required byte[] Ciphertext { get; set; }
}
