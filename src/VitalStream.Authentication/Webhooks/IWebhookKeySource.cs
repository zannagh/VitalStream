// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>Where a new webhook's group keys come from: an unlocked session, or a management key's own wraps.</summary>
public interface IWebhookKeySource
{
    /// <summary>Gets the management key that issues; null for the owner's session.</summary>
    Guid? IssuedBy { get; }

    /// <summary>Fills the credential's key material and returns its group wraps; null when there are no current keys for all groups.</summary>
    List<KeyWrap>? Prepare(ApiCredential credential, byte[] secret, User user, IReadOnlyList<TypeGroup> groups);
}
