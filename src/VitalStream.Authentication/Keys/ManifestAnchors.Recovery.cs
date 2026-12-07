// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>A recovery waiting its 24 hours, kept in the anchor file: what it carries out and from when it counts.</summary>
public sealed partial class ManifestAnchors
{
    /// <summary>Records a recovery request. Call under the account's lock before its row commits; another one waiting throws.</summary>
    public void RecordRecovery(Guid userId, string manifestHash, DateTimeOffset requestedAt)
    {
        if (RecoveryOf(userId) is { } waiting && waiting.ManifestHash != manifestHash)
        {
            throw new InvalidOperationException("Another recovery waits.");
        }

        ChangeOrAdd(userId, entry => entry.PhoneRecovery is null, entry => entry.PhoneRecovery = new PhoneRecoveryAnchor(manifestHash, requestedAt));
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
}
