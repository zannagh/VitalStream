// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// An API consumer's credential <c>vs_&lt;id&gt;_&lt;secret&gt;</c>. The secret is never stored: only a verifier derived
/// from it and its access key, wrapped under a key derived from it. The access key wraps the granted groups' keys
/// (rows of <see cref="KeyWrap"/> with this credential id) and is also sealed under the root key, so a group rotation
/// in an unlocked session can wrap the new group key for it. Revoking removes both copies and every group wrap.
/// </summary>
public sealed class ApiCredential
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public required string Name { get; set; }

    public required byte[] Verifier { get; set; }

    /// <summary>Gets or sets the scopes: <c>read:&lt;group&gt;</c>, <c>write:&lt;group&gt;</c>, <c>write:&lt;restricted type&gt;</c>, <c>writes:read</c>.</summary>
    public required string[] Scopes { get; set; }

    /// <summary>Gets or sets the key epoch of the account when the credential was made; part of its wraps' AAD.</summary>
    public int KeyEpoch { get; set; }

    /// <summary>Gets or sets the nonce of the access key wrapped under the secret's KEK; null once revoked.</summary>
    public byte[]? AccessWrapNonce { get; set; }

    /// <summary>Gets or sets the access key wrapped under the secret's KEK; null once revoked.</summary>
    public byte[]? AccessWrapCiphertext { get; set; }

    /// <summary>Gets or sets the access key sealed under the root key of <see cref="KeyEpoch"/>; null once revoked.</summary>
    public byte[]? SealedAccessKey { get; set; }

    /// <summary>
    /// Gets or sets, on a management key only, the public key its webhooks' access keys are sealed to; derived from the
    /// root key, so an unlocked session opens them.
    /// </summary>
    public byte[]? EscrowPublicKey { get; set; }

    /// <summary>
    /// Gets or sets the SHA-256 of <see cref="SealedAccessKey"/> when that is sealed to the escrow key. Anyone can seal to
    /// a public key, so the tagged hash is what says the server did.
    /// </summary>
    public byte[]? SealedKeyHash { get; set; }

    /// <summary>Gets or sets the management key that made this webhook key; null when the owner did.</summary>
    public Guid? IssuedBy { get; set; }

    /// <summary>Gets or sets the networks (IPv4 /24, IPv6 /48) the credential was used from, oldest first, at most a few.</summary>
    public string[] KnownNetworks { get; set; } = [];

    public DateTimeOffset? LastUsedAt { get; set; }

    /// <summary>
    /// Gets or sets when the owner muted this consumer on the phone: its waiting writes were refused and it may queue no
    /// more until unmuted. Bookkeeping, outside the integrity tag (muting can only take rights away).
    /// </summary>
    public DateTimeOffset? MutedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>Gets or sets a value indicating whether it was revoked as leaked and its groups were rotated.</summary>
    public bool RevokedForCause { get; set; }

    /// <summary>
    /// Gets or sets the server's integrity tag over the fields that authorise the credential (id, owner, verifier, scopes,
    /// expiry, revocation, key epoch), keyed outside the database; a row a database writer made or changed fails it.
    /// </summary>
    public byte[]? RowMac { get; set; }
}
