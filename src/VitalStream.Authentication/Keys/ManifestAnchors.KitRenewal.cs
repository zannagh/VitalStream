// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>A new kit waiting its 24 hours, kept in the anchor file outside Postgres.</summary>
public sealed partial class ManifestAnchors
{
    /// <summary>Records a waiting new kit. Call under the account's lock before its row commits; another one waiting throws.</summary>
    public void RecordKitRenewal(Guid userId, PhoneRecoveryAnchor renewal)
    {
        if (KitRenewalOf(userId) is { } waiting && waiting.RequestHash != renewal.RequestHash)
        {
            throw new InvalidOperationException("Another new kit waits.");
        }

        ChangeOrAdd(userId, entry => entry.KitRenewal is null, entry => entry.KitRenewal = renewal);
    }

    /// <summary>Forgets the waiting new kit: cancelled, carried out, or no longer fitting.</summary>
    public void EndKitRenewal(Guid userId) =>
        ChangeOrAdd(userId, entry => entry.KitRenewal is not null, entry => entry.KitRenewal = null);

    /// <summary>The waiting new kit of the account, if any.</summary>
    public PhoneRecoveryAnchor? KitRenewalOf(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.KitRenewal;
        }
    }

    /// <summary>The accounts whose new kit has waited <paramref name="wait"/> by <paramref name="now"/>.</summary>
    public IReadOnlyList<Guid> DueKitRenewals(DateTimeOffset now, TimeSpan wait)
    {
        lock (gate)
        {
            return [.. Load().Where(e => e.Value.KitRenewal is { } waiting && waiting.RequestedAt + wait <= now).Select(e => e.Key)];
        }
    }
}
