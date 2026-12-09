// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// A new webhook on an account whose phone holds the keys, made by the owner or by a management key
/// (<paramref name="issuedBy"/>): the server has no key to seal, so the hook is made with none and paused
/// (<see cref="CredentialPause.New"/>) until the phone approves its key with a credential grant.
/// </summary>
public sealed class PhoneApprovalKeySource(Guid? issuedBy = null, Guid? credentialId = null) : IWebhookKeySource
{
    public Guid? IssuedBy => issuedBy;

    public Guid CredentialId { get; } = credentialId ?? Guid.NewGuid();

    public bool AwaitsPhone => true;

    public List<KeyWrap>? Wraps(ApiCredential credential, User user, IReadOnlyList<TypeGroup> groups) => [];
}
