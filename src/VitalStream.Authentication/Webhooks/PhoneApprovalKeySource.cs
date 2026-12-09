// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// A new webhook on an account whose phone holds the keys, made by the owner or by a management key
/// (<paramref name="issuedBy"/>): the server has no key to seal, so the hook is made with none and paused
/// (<see cref="CredentialPause.New"/>) until the phone approves its key with a credential grant.
/// </summary>
public sealed class PhoneApprovalKeySource(Guid? issuedBy = null) : IWebhookKeySource
{
    public Guid? IssuedBy => issuedBy;

    /// <summary>Gets the new key's id, always the server's own pick.</summary>
    public Guid CredentialId { get; } = Guid.NewGuid();

    public bool AwaitsPhone => true;

    public List<KeyWrap>? Wraps(ApiCredential credential, User user, IReadOnlyList<TypeGroup> groups) => [];
}
