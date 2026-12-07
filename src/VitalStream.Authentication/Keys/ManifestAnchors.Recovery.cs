// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>A recovery waiting its 24 hours, kept in the anchor file: what it carries out and from when it counts.</summary>
public sealed partial class ManifestAnchors
{
    /// <summary>Records a recovery request. Call under the account's lock before its row commits; another one waiting throws.</summary>
    public void RecordRecovery(Guid userId, PhoneRecoveryAnchor recovery)
    {
        if (RecoveryOf(userId) is { } waiting && waiting.RequestHash != recovery.RequestHash)
        {
            throw new InvalidOperationException("Another recovery waits.");
        }

        ChangeOrAdd(userId, entry => entry.PhoneRecovery is null, entry => entry.PhoneRecovery = recovery);
    }

    /// <summary>Lets no recovery start before <paramref name="until"/>; a later block only lengthens it.</summary>
    public void BlockRecoveries(Guid userId, DateTimeOffset until) =>
        ChangeOrAdd(userId, entry => entry.RecoveryBlockedUntil is not { } current || current < until, entry => entry.RecoveryBlockedUntil = until);

    /// <summary>Until when no recovery may start; null when one may.</summary>
    public DateTimeOffset? RecoveryBlockedUntil(Guid userId, DateTimeOffset now)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.RecoveryBlockedUntil is { } until && until > now ? until : null;
        }
    }

    /// <summary>Forgets the waiting recovery: cancelled, carried out, or no longer fitting.</summary>
    public void EndRecovery(Guid userId) =>
        ChangeOrAdd(userId, entry => entry.PhoneRecovery is not null, entry => entry.PhoneRecovery = null);

    /// <summary>The waiting recovery of the account, if any.</summary>
    public PhoneRecoveryAnchor? RecoveryOf(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.PhoneRecovery;
        }
    }

    /// <summary>The accounts whose recovery has waited <paramref name="wait"/> by <paramref name="now"/>.</summary>
    public IReadOnlyList<Guid> DueRecoveries(DateTimeOffset now, TimeSpan wait)
    {
        lock (gate)
        {
            return [.. Load().Where(e => e.Value.PhoneRecovery is { } waiting && waiting.RequestedAt + wait <= now).Select(e => e.Key)];
        }
    }

    /// <summary>Records that the web cancelled a recovery; the next one only the pinned phone can cancel.</summary>
    public void UseWebCancel(Guid userId) =>
        ChangeOrAdd(userId, entry => !entry.RecoveryWebCancelUsed, entry => entry.RecoveryWebCancelUsed = true);

    /// <summary>Gives the web its one cancel back: the pinned phone acted, or a recovery was carried out.</summary>
    public void RestoreWebCancel(Guid userId) =>
        ChangeOrAdd(userId, entry => entry.RecoveryWebCancelUsed, entry => entry.RecoveryWebCancelUsed = false);

    /// <summary>Whether the web used its one cancel.</summary>
    public bool WebCancelUsed(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.RecoveryWebCancelUsed == true;
        }
    }
}
