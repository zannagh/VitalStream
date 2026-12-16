// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Who makes a new webhook: the owner, or a management key (<paramref name="issuedBy"/>). The server has no key to seal,
/// so the hook is made with none and paused (<see cref="CredentialPause.New"/>) until the phone approves its key with a
/// credential grant.
/// </summary>
public sealed class PhoneApprovalKeySource(Guid? issuedBy = null)
{
    /// <summary>Gets the management key that issues; null for the owner's session.</summary>
    public Guid? IssuedBy => issuedBy;

    /// <summary>Gets the new key's id, always the server's own pick.</summary>
    public Guid CredentialId { get; } = Guid.NewGuid();
}
