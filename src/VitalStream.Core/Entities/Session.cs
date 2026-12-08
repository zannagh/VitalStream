// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// A signed-in browser. The cookie holds a random 256-bit id; only its SHA-256 hash is stored, so a database reader cannot
/// take over a session. <see cref="Id"/> is a separate handle for listing and revoking sessions.
/// </summary>
public sealed class Session
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public required byte[] IdHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }

    /// <summary>Gets or sets how the session signed in; adding or removing a passkey needs a passkey sign-in.</summary>
    public SignInMethod Method { get; set; }

    /// <summary>Gets or sets the passkey the session signed in with: removing it ends the session.</summary>
    public Guid? PasskeyId { get; set; }

    /// <summary>The absolute end, however active the session is.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>
    /// Gets or sets the server's integrity tag over the session's owner, id hash and times, keyed outside the database;
    /// a session row moved to another account or made younger fails it.
    /// </summary>
    public byte[]? RowMac { get; set; }
}
