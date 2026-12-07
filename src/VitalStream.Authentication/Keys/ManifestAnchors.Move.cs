// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// The move from server keys to phone keys as the anchor records it (docs/phone-keys.md): noted when the owner starts it,
/// bound to the committed server manifest; the phone's change 2 proposed only for that move; moved for good once that
/// change 2 is committed (<see cref="AnchorEntry.MovedAtCounter"/>). A database writer cannot invent a move: the anchor
/// never saw one.
/// </summary>
public sealed partial class ManifestAnchors
{
    /// <summary>
    /// Notes a move the owner started, bound to the committed server manifest, until <paramref name="until"/>. Only while
    /// that manifest is committed with nothing proposed in either format, no phone chain or opt-in exists, and the account
    /// has not moved; a move noted before is replaced. Returns the bound counter and hash, or null when refused.
    /// </summary>
    public (long Counter, byte[] Hash)? RecordPhoneMove(Guid userId, Guid moveId, DateTimeOffset until)
    {
        if (IsLost)
        {
            return null;
        }

        lock (gate)
        {
            var current = Load().GetValueOrDefault(userId);
            if (Tombstoned(userId) || current is not { Committed: { } committed, Pending.Count: 0 }
                || current.PhoneCommitted is not null || current.PhonePending.Count > 0 || current.PhoneOptInAt is not null
                || current.MovedAtCounter is not null || current.PhoneMove?.Proposed is not null
                || current.KeysGoneAtCounter == committed.Counter)
            {
                return null;
            }

            var entry = Copy(current);
            entry.PhoneMove = new PhoneMoveAnchor
            {
                MoveId = moveId,
                Counter = committed.Counter,
                Hash = committed.Hash,
                Until = until,
            };
            Store(userId, entry);
            return (committed.Counter, committed.Hash);
        }
    }

    /// <summary>
    /// Forgets a noted move that has no change 2 proposed. True when there is none left for <paramref name="moveId"/>.
    /// </summary>
    public bool CancelPhoneMove(Guid userId, Guid moveId)
    {
        lock (gate)
        {
            if (Load().GetValueOrDefault(userId) is not { PhoneMove: { } move } current || move.MoveId != moveId)
            {
                return true;
            }

            if (move.Proposed is not null)
            {
                return false;
            }

            var entry = Copy(current);
            entry.PhoneMove = null;
            Store(userId, entry);
            return true;
        }
    }

    /// <summary>
    /// Records the move's change 2 about to be committed as the account's first phone head: only for the noted move, before
    /// its end, while the committed server manifest is still the one the move is bound to and nothing else is proposed.
    /// The same change 2 proposed again, whose commit never showed, is taken too. Anything else throws
    /// <see cref="InvalidOperationException"/>; call before the commit, so it stops it.
    /// </summary>
    public void ProposePhoneMove(Guid userId, Guid moveId, PhoneAnchor proposed, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(proposed);
        lock (gate)
        {
            var current = Load().GetValueOrDefault(userId);
            var move = current?.PhoneMove;
            var bound = move is not null && move.MoveId == moveId && now <= move.Until && current!.Pending.Count == 0
                && current.Committed is { } committed && committed.Counter == move.Counter
                && committed.Hash.AsSpan().SequenceEqual(move.Hash)
                && current.PhoneCommitted is null && current.MovedAtCounter is null
                && (move.Proposed is null || SamePhone(move.Proposed, proposed))
                && current.PhonePending.All(p => SamePhone(p, proposed));
            if (IsLost || Tombstoned(userId) || !bound)
            {
                throw new InvalidOperationException("The change 2 does not follow the noted move.");
            }

            var entry = Copy(current);
            entry.PhoneMove = new PhoneMoveAnchor
            {
                MoveId = move!.MoveId, Counter = move.Counter, Hash = move.Hash, Until = move.Until,
                Proposed = proposed, ProposedAt = move.ProposedAt ?? now,
            };
            if (!entry.PhonePending.Any(p => SamePhone(p, proposed)))
            {
                entry.PhonePending.Add(proposed);
            }

            Store(userId, entry);
        }
    }

    /// <summary>Whether the account moved to phone keys through this server; for good, until a reset.</summary>
    public bool IsMoved(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId) is { MovedAtCounter: not null };
        }
    }

    /// <summary>The counter of the last server manifest when the account moved to phone keys; null while it has not.</summary>
    public long? MovedAtCounterOf(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.MovedAtCounter;
        }
    }
}
