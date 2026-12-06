// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// A browser reader grant the phone signed and the server accepted (docs/web-reading.md). Only <see cref="Signed"/> counts:
/// it is in force while the newest manifest the anchor vouches for lists its SHA-256. The other columns are for lists
/// and sweeps, and are never trusted for access.
/// </summary>
public sealed class BrowserGrantRow
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public Guid RequestId { get; set; }

    /// <summary>Gets or sets the signed grant, exactly as the phone sent it.</summary>
    public required byte[] Signed { get; set; }

    /// <summary>Gets or sets the groups it opens, by name, for lists.</summary>
    public required string[] Groups { get; set; }

    /// <summary>
    /// Gets or sets the request's sealed signing key, taken over when the grant answered it: every sealed read must carry
    /// its MAC, so a session cookie alone reads nothing. Never listed.
    /// </summary>
    public byte[]? SealedAuthKey { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    /// <summary>
    /// Gets or sets when it was stopped from the web. Without proof from the phone, so the phone is told and signs the removal;
    /// the server serves nothing for it from then on.
    /// </summary>
    public DateTimeOffset? StoppedAt { get; set; }

    /// <summary>
    /// Gets or sets whether the owner lets this browser keep a sealed copy of what it read (docs/web-reading.md): only then is
    /// the change feed served to it. Off unless the owner turns it on; it gives the reader nothing a range read would not.
    /// </summary>
    public bool CacheOn { get; set; }
}
