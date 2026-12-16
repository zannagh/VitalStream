// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// A single-use setup token, invite code, or a phone's setup or recovery code. Only its hash is stored. There is at most one setup token row,
/// used or not, so issuing a new one means replacing it.
/// </summary>
public sealed class OneTimeToken
{
    public required byte[] IdHash { get; set; }

    public TokenPurpose Purpose { get; set; }

    /// <summary>The account that issued it; null only for the setup token, which exists before any account.</summary>
    public Guid? UserId { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }

    /// <summary>
    /// Gets or sets the server's integrity tag over the hash, purpose, owner and expiry, keyed outside the database; a
    /// code moved to another account, purpose or expiry fails it.
    /// </summary>
    public byte[]? RowMac { get; set; }
}
