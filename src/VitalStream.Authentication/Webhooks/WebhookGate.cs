// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Whether a webhook may deliver: both its rows pass their integrity tags, its key material is live and of the account's
/// key epoch (the stored and the anchored one), and the anchor outside Postgres neither lists it as revoked nor the
/// account as deleted. The same conditions as for an API credential (<see cref="CredentialAuthenticator"/>), so rows put
/// back from a backup deliver nothing.
/// </summary>
public sealed class WebhookGate(WebhookIntegrity webhooks, CredentialIntegrity credentials, ManifestAnchors anchors, TimeProvider time)
{
    public bool Allows(Webhook webhook, ApiCredential credential, int accountEpoch)
    {
        ArgumentNullException.ThrowIfNull(credential);
        return IsAuthentic(webhook, credential)
            && credential.RevokedAt is null
            && time.GetUtcNow() < credential.ExpiresAt
            && credential.KeyEpoch == accountEpoch
            && anchors.AnchoredKeyEpoch(credential.UserId) == accountEpoch
            && !anchors.IsLost
            && !anchors.IsCredentialRevoked(credential.UserId, credential.Id)
            && !anchors.IsManagementKeyLeaked(credential.UserId, credential.IssuedBy, credential.PublicKeyFrom, webhook.CreatedBy)
            && !anchors.IsDeleted(credential.UserId);
    }

    /// <summary>Whether the owner paused it, whatever its row says.</summary>
    public bool IsPausedByOwner(Webhook webhook)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        return anchors.IsWebhookPaused(webhook.UserId, webhook.Id);
    }

    /// <summary>Whether an allowed hook may send records now: active, and not paused by the owner.</summary>
    public bool IsActive(Webhook webhook)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        return webhook.State == WebhookState.Active && !IsPausedByOwner(webhook);
    }

    /// <summary>Whether the rows are ones this server wrote, whatever their state.</summary>
    public bool IsAuthentic(Webhook webhook, ApiCredential credential)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        ArgumentNullException.ThrowIfNull(credential);
        return webhook.CredentialId == credential.Id && webhook.UserId == credential.UserId
            && CredentialScopes.IsHook(credential.Scopes)
            && webhooks.Verify(webhook) && credentials.Verify(credential);
    }
}
