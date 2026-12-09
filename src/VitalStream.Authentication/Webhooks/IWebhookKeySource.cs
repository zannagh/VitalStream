// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>Where a new webhook's sealed group keys come from: an unlocked session, or an agent that sealed them itself.</summary>
public interface IWebhookKeySource
{
    /// <summary>Gets the management key that issues; null for the owner's session.</summary>
    Guid? IssuedBy { get; }

    /// <summary>Gets the id of the new key; the wraps are bound to it.</summary>
    Guid CredentialId { get; }

    /// <summary>The group wraps for <paramref name="credential"/>; null when there are no current keys for the groups.</summary>
    List<KeyWrap>? Wraps(ApiCredential credential, User user, IReadOnlyList<TypeGroup> groups);

    /// <summary>Gets whether the hook is made with no keys, paused until the account's phone approves it.</summary>
    bool AwaitsPhone => false;
}
