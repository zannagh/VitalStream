// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// The anchor of accounts whose phone holds the keys: the opt-in, and the newest phone-signed manifest with the hash of its
/// pin, proposed before its transaction commits and confirmed after, like the server's own manifests.
/// </summary>
public sealed partial class ManifestAnchors
{
    /// <summary>
    /// Records that the account opted in to phone-held keys. Only while nothing is anchored for it in either format; the
    /// caller must also have seen no manifest in the database, in the same transaction that sets the opt-in there. True
    /// when recorded (or recorded before).
    /// </summary>
    public bool RecordPhoneOptIn(Guid userId, DateTimeOffset now)
    {
        lock (gate)
        {
            var current = Load().GetValueOrDefault(userId);
            if (Tombstoned(userId) || current is { Committed: not null } or { Pending.Count: > 0 } or { PhoneCommitted: not null }
                or { PhonePending.Count: > 0 })
            {
                return false;
            }

            if (current?.PhoneOptInAt is null)
            {
                var entry = Copy(current);
                entry.PhoneOptInAt = now;
                Store(userId, entry);
            }

            return true;
        }
    }

    /// <summary>
    /// Records a phone-signed manifest about to be committed. <paramref name="expected"/> is the head the caller read and
    /// checked (<see cref="CheckPhone"/>), or null for the account's first manifest. Checked and recorded under one lock,
    /// so two requests cannot both build on the same head, and a first manifest is taken only while the anchor still
    /// holds that the account has none (<see cref="HoldsNoManifest"/>): reading that and anchoring the genesis cannot be
    /// raced. Anything else throws <see cref="InvalidOperationException"/>; call before the commit, so it stops it.
    /// </summary>
    public void ProposePhone(Guid userId, PhoneAnchor proposed, PhoneAnchor? expected)
    {
        ArgumentNullException.ThrowIfNull(proposed);
        var fresh = expected is not null || (!IsLost && StartCheck.IsCompleted);
        lock (gate)
        {
            var current = Load().GetValueOrDefault(userId);
            var follows = expected is null ? fresh && NoManifest(current) : SamePhone(current?.PhoneCommitted, expected);
            if (Tombstoned(userId) || !follows)
            {
                throw new InvalidOperationException("The phone manifest does not follow the anchored one.");
            }

            var entry = Copy(current);
            entry.KeysGoneAtCounter = null;
            entry.PhonePending.Add(proposed);
            if (entry.PhonePending.Count > MaxPending)
            {
                entry.PhonePending.RemoveAt(0);
            }

            Store(userId, entry);
        }
    }

    /// <summary>Records that a proposed phone-signed manifest is committed.</summary>
    public void ConfirmPhone(Guid userId, PhoneAnchor confirmed)
    {
        lock (gate)
        {
            Store(userId, PromotedPhone(Copy(Load().GetValueOrDefault(userId)), confirmed));
        }
    }

    /// <summary>
    /// Whether the anchor vouches for <paramref name="head"/>, the newest phone-signed manifest and pin the database holds:
    /// the committed one, or a proposed one (which then becomes the committed one). Never for an older one or one never
    /// proposed here, so a database put back, or a chain or pin written into it, is not built on.
    /// </summary>
    public bool CheckPhone(Guid userId, PhoneAnchor head)
    {
        ArgumentNullException.ThrowIfNull(head);
        lock (gate)
        {
            if (Tombstoned(userId) || Load().GetValueOrDefault(userId) is not { } entry)
            {
                return false;
            }

            if (SamePhone(entry.PhoneCommitted, head))
            {
                return true;
            }

            if (!entry.PhonePending.Any(p => SamePhone(p, head)))
            {
                return false;
            }

            Store(userId, PromotedPhone(Copy(entry), head));
            return true;
        }
    }

    private static AnchorEntry PromotedPhone(AnchorEntry entry, PhoneAnchor anchor)
    {
        if (entry.PhoneCommitted is null || anchor.Counter > entry.PhoneCommitted.Counter)
        {
            entry.PhoneCommitted = anchor;
        }

        entry.PhonePending.RemoveAll(p => p.Counter <= entry.PhoneCommitted.Counter);
        return entry;
    }

    private static bool SamePhone(PhoneAnchor? a, PhoneAnchor b) =>
        a is not null && a.Counter == b.Counter && a.Hash.AsSpan().SequenceEqual(b.Hash) && a.PinHash.AsSpan().SequenceEqual(b.PinHash);
}
