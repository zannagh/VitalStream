// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// A private key the phone sealed under its root key (<c>key-seal</c>: the identity key, a group key, or an older group
/// key kept for history), or the root key sealed under the recovery code (<c>recovery-seal</c>), kept for a phone that has
/// to recover (docs/phone-keys.md). Opaque here: the server holds neither key and cannot open any of them.
/// </summary>
public sealed class PhoneKeySealRow
{
    public Guid UserId { get; set; }

    public Guid Id { get; set; }

    /// <summary>Gets or sets whether it is a key under the root key or the root key under the recovery code.</summary>
    public bool IsRecovery { get; set; }

    /// <summary>Gets or sets the root key's key epoch.</summary>
    public long KeyEpoch { get; set; }

    /// <summary>Gets or sets <c>identity</c> or a group name; <c>recovery</c> for the recovery seal.</summary>
    public required string Target { get; set; }

    /// <summary>Gets or sets the group epoch; 0 for the identity key and the recovery seal.</summary>
    public long GroupEpoch { get; set; }

    /// <summary>Gets or sets the public key the seal's context names (the identity key's for the recovery seal).</summary>
    public required byte[] PublicKey { get; set; }

    /// <summary>Gets or sets the recovery id of the recovery seal; null for the others.</summary>
    public Guid? RecoveryId { get; set; }

    /// <summary>Gets or sets the recovery code's verifier, on the recovery seal only (<c>RecoveryVerifier</c>).</summary>
    public byte[]? Verifier { get; set; }

    /// <summary>Gets or sets the sealed key, 80 bytes.</summary>
    public required byte[] Sealed { get; set; }
}
