// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// The one place that decides whether a credential's row is to be believed. Every path that gives a credential something
/// (a request, a group key, a delivery, a new secret) asks here first: is the anchor file readable, is the row authentic,
/// and does the anchor call it revoked. Expiry and key epoch are the caller's, since they differ by purpose.
/// </summary>
public sealed class CredentialGuard(CredentialIntegrity integrity, ManifestAnchors anchors)
{
    /// <summary>Gets a value indicating whether the anchor can be asked; nothing is made or given out otherwise.</summary>
    public bool IsAnchorReadable => !anchors.IsLost;

    /// <summary>Whether the row is as this server wrote it, whatever its state. A malformed row is not.</summary>
    public bool IsAuthentic(ApiCredential credential) => integrity.Verify(credential);

    /// <summary>What may be believed about the row. <paramref name="retiring"/>: this very call anchored its revocation; <paramref name="deleting"/>: it anchored its webhook's deletion.</summary>
    public KeyStanding Check(ApiCredential credential, bool retiring = false, bool deleting = false)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (anchors.IsLost)
        {
            return KeyStanding.AnchorLost;
        }

        if (!integrity.Verify(credential))
        {
            return KeyStanding.Tampered;
        }

        return credential.RevokedAt is not null
            || (!retiring && anchors.IsCredentialRevoked(credential.UserId, credential.Id))
            || (!deleting && credential.WebhookId is { } webhook && anchors.IsWebhookDeleted(credential.UserId, webhook))
            || anchors.IsDeleted(credential.UserId)
            ? KeyStanding.Ended
            : anchors.IsManagementKeyLeaked(credential.UserId, credential.IssuedBy, credential.PublicKeyFrom) ? KeyStanding.Leaked
            : KeyStanding.Sound;
    }

    public bool IsSound(ApiCredential credential) => Check(credential) == KeyStanding.Sound;
}
