// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// The anchor of accounts whose phone holds the keys: the opt-in, and the newest phone-signed manifest with the hash of its
/// pin, proposed before its transaction commits and confirmed after.
/// </summary>
public sealed partial class ManifestAnchors
{
    /// <summary>
    /// Records that the account opted in to phone-held keys. Only while nothing is anchored for it in either format, or a
    /// reset took its keys at the committed manifest; a reset carried out later clears an opt-in that was used (some
    /// manifest was anchored), so a genesis after such a reset needs one recorded after it, and keeps one never used (the
    /// account still waits for its first phone). The caller must also have seen no manifest in the database, in the same
    /// transaction that sets the opt-in there. True when recorded (or recorded before).
    /// </summary>
    public bool RecordPhoneOptIn(Guid userId, DateTimeOffset now)
    {
        lock (gate)
        {
            var current = Load().GetValueOrDefault(userId);
            var anchored = current is { Pending.Count: > 0 } or { PhoneCommitted: not null } or { PhonePending.Count: > 0 }
                || (current?.Committed is { } committed && current.KeysGoneAtCounter != committed.Counter);
            if (Tombstoned(userId) || anchored)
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
    /// so two requests cannot both build on the same head. A first manifest is taken only while the anchor still holds
    /// that the account has none (<see cref="HoldsNoManifest"/>) and an opt-in is recorded, so reading that and anchoring
    /// the genesis cannot be raced. The same genesis proposed again, whose earlier commit never showed, is taken too, so an
    /// interrupted first request does not lock the account out. Anything else throws <see cref="InvalidOperationException"/>;
    /// call before the commit, so it stops it.
    /// </summary>
    public void ProposePhone(Guid userId, PhoneAnchor proposed, PhoneAnchor? expected)
    {
        ArgumentNullException.ThrowIfNull(proposed);
        lock (gate)
        {
            var current = Load().GetValueOrDefault(userId);
            var follows = expected is null
                ? !IsLost && StartCheck.IsCompleted && current?.PhoneOptInAt is not null && NoManifest(current, proposed)
                : SamePhone(current?.PhoneCommitted, expected);
            if (Tombstoned(userId) || !follows)
            {
                throw new InvalidOperationException("The phone manifest does not follow the anchored one.");
            }

            if (current!.PhonePending.Any(p => SamePhone(p, proposed)))
            {
                return;
            }

            var entry = Copy(current);
            entry.PhonePending.Add(proposed);
            if (entry.PhonePending.Count > MaxPending)
            {
                entry.PhonePending.RemoveAt(0);
            }

            Store(userId, entry);
        }
    }

    /// <summary>
    /// Records that a proposed phone-signed manifest is committed; only while it is still proposed. A confirmation that
    /// arrives after a reset forgot the chain (or after the head moved past it) changes nothing, so it can never bring back
    /// a head whose rows the reset deleted, which would hold the account at 503.
    /// </summary>
    public void ConfirmPhone(Guid userId, PhoneAnchor confirmed)
    {
        ArgumentNullException.ThrowIfNull(confirmed);
        lock (gate)
        {
            if (Load().GetValueOrDefault(userId) is { } entry && entry.PhonePending.Any(p => SamePhone(p, confirmed)))
            {
                Store(userId, PromotedPhone(Copy(entry), confirmed));
            }
        }
    }

    /// <summary>
    /// Forgets the proposed manifests that never became the head. Call under the account's lock, so none is on its way, after
    /// <see cref="CheckPhone"/> vouched for the head the database holds. A genesis keeps its proposal, to be sent again.
    /// </summary>
    public void EndPhoneProposals(Guid userId)
    {
        lock (gate)
        {
            if (Load().GetValueOrDefault(userId) is { PhoneCommitted: not null, PhonePending.Count: > 0 } current)
            {
                var entry = Copy(current);
                entry.PhonePending.Clear();
                Store(userId, entry);
            }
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
                if (entry.PhoneCommitted!.PhoneId is null && head.PhoneId is not null)
                {
                    // Anchored by an earlier server. The caller read the phone from the pin whose hash just matched.
                    var named = Copy(entry);
                    named.PhoneCommitted = head;
                    Store(userId, named);
                }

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

    /// <summary>
    /// Whether the anchor holds a phone-signed manifest of the account, committed or proposed, or is lost: then a database
    /// without one cannot be vouched for. Changes nothing.
    /// </summary>
    public bool HoldsPhoneChain(Guid userId)
    {
        lock (gate)
        {
            return IsLost || (Load().GetValueOrDefault(userId) is { } entry && (entry.PhoneCommitted is not null || entry.PhonePending.Count > 0));
        }
    }

    /// <summary>The account's committed head as the anchor holds it, without asking the database; null when it holds none.</summary>
    public PhoneAnchor? PhoneHeadOf(Guid userId)
    {
        lock (gate)
        {
            return Tombstoned(userId) ? null : Load().GetValueOrDefault(userId)?.PhoneCommitted;
        }
    }

    /// <summary>
    /// Whether a proposed manifest names another phone than the committed one: a takeover under way, or one whose commit
    /// never answered. Only the head in the database says which (<see cref="CheckPhone"/>).
    /// </summary>
    public bool HoldsOpenTakeover(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId) is { PhoneCommitted: { } committed } entry
                && entry.PhonePending.Any(p => p.PhoneId is { } phone && phone != committed.PhoneId);
        }
    }

    private static AnchorEntry PromotedPhone(AnchorEntry entry, PhoneAnchor anchor)
    {
        if (entry.PhoneCommitted is null || anchor.Counter > entry.PhoneCommitted.Counter)
        {
            entry.PhoneCommitted = anchor with { PhoneId = anchor.PhoneId ?? entry.PhonePending.Find(p => SamePhone(p, anchor))?.PhoneId };
        }

        entry.PhonePending.RemoveAll(p => p.Counter <= entry.PhoneCommitted.Counter);

        // The move's change 2 committed: the account moved for good, and its old private keys went in that transaction.
        if (entry.PhoneMove is { Proposed: { } moved } move && SamePhone(entry.PhoneCommitted, moved))
        {
            (entry.MovedAtCounter, entry.MovedAt, entry.PhoneMove) = (move.Counter, move.ProposedAt, null);
        }

        // A committed phone-signed manifest ends a reset's "no manifest" for good. While one is only proposed, it holds that
        // answer back by itself, and the record stays so the same genesis can be proposed again.
        entry.KeysGoneAtCounter = null;
        return entry;
    }

    private static bool SamePhone(PhoneAnchor? a, PhoneAnchor b) =>
        a is not null && a.Counter == b.Counter && a.Hash.AsSpan().SequenceEqual(b.Hash) && a.PinHash.AsSpan().SequenceEqual(b.PinHash);
}
