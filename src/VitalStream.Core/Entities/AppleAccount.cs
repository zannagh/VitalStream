// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// An Apple account linked to a VitalStream account, so it can sign in with Apple. Apple accounts are found by
/// <see cref="Subject"/> only; the email address is shown to the owner and never used to find or match an account.
/// </summary>
public sealed class AppleAccount
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>Gets or sets Apple's user identifier (<c>sub</c>), stable for one developer team.</summary>
    public required string Subject { get; set; }

    /// <summary>Gets or sets the address Apple shared at linking, if any. Informational only.</summary>
    public string? Email { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="Email"/> is a private relay address.</summary>
    public bool IsPrivateEmail { get; set; }

    public DateTimeOffset LinkedAt { get; set; }

    /// <summary>
    /// Gets or sets the server's integrity tag over the link (id, owner, subject, link time), keyed outside the database;
    /// a link a database writer added or moved fails it and signs nobody in.
    /// </summary>
    public byte[]? RowMac { get; set; }
}
