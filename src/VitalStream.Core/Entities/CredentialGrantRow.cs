// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// The phone's re-approval of an API reader or webhook key after the move to phone keys (docs/phone-keys.md): the signed
/// credential grant, listed in a phone manifest, whose wraps are the credential's <see cref="KeyWrap"/> rows at
/// <see cref="KeyEpoch"/>. One per credential; a new approval replaces it.
/// </summary>
public sealed class CredentialGrantRow
{
    /// <summary>Gets or sets the grant id, as signed.</summary>
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public Guid CredentialId { get; set; }

    /// <summary>Gets or sets the signed grant, as the phone sent it; every read checks it again.</summary>
    public required byte[] Signed { get; set; }

    /// <summary>Gets or sets the phone manifest's key epoch the wraps were made under.</summary>
    public long KeyEpoch { get; set; }

    public DateTimeOffset ApprovedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}
