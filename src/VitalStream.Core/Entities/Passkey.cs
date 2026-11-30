// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>A WebAuthn credential used to log in.</summary>
public sealed class Passkey
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public required byte[] CredentialId { get; set; }

    public required byte[] PublicKey { get; set; }

    public long SignCount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the server's integrity tag over the row (id, owner, credential id, public key, creation time), keyed
    /// outside the database; a passkey row a database writer added or changed fails it and signs nobody in.
    /// </summary>
    public byte[]? RowMac { get; set; }
}
