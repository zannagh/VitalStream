// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// The owner's new webhook on an account whose phone holds the keys: the server has no key to seal, so the hook is made
/// with none and paused (<see cref="CredentialPause.New"/>) until the phone approves its key with a credential grant.
/// </summary>
public sealed class PhoneApprovalKeySource : IWebhookKeySource
{
    public Guid? IssuedBy => null;

    public Guid CredentialId { get; } = Guid.NewGuid();

    public bool AwaitsPhone => true;

    public List<KeyWrap>? Wraps(ApiCredential credential, User user, IReadOnlyList<TypeGroup> groups) => [];
}
