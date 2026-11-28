// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Unlocked keys, held in this process only and per session: never written anywhere, gone on restart. An entry ends
/// after <see cref="IdleTimeout"/> without use, <see cref="MaxLifetime"/> after the unlock, on lock or sign-out, and
/// when its session ends (the <see cref="KeyVaultSweeper"/> drops entries whose session is gone). Ending an entry
/// disposes its keys, which zeroes them; a use in progress finishes first, since both take the entry's lock. A lock
/// or sign-out wins over an unlock that was still running when it came (<see cref="BeginUnlock"/>).
/// </summary>
public sealed class KeyVault(TimeProvider time) : IDisposable
{
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(15);

    public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(8);

    /// <summary>How recent a typed passphrase must be for a sensitive action (step-up).</summary>
    public static readonly TimeSpan StepUpWindow = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<Guid, VaultEntry> entries = new();

    // A lock is remembered while an unlock that started before it is still running, however long that takes (a
    // rewrap may be retried by the execution strategy), and forgotten once none is.
    private readonly ConcurrentDictionary<Guid, long> locks = new();

    // The same per account: locking an account (after its keys changed) refuses every unlock of it still running, in any
    // session, also one whose session held no entry yet; it would otherwise store the keys it read before the change.
    private readonly ConcurrentDictionary<Guid, long> accountLocks = new();

    private readonly SortedSet<long> running = [];

    private long tickets;

    public int Count => entries.Count;

    /// <summary>
    /// Takes a ticket before an unlock starts; <see cref="Store"/> refuses it if the session was locked since. The
    /// caller hands it back with <see cref="EndUnlock"/> when the unlock is over, stored or not.
    /// </summary>
    public long BeginUnlock()
    {
        lock (running)
        {
            var ticket = Interlocked.Increment(ref tickets);
            running.Add(ticket);
            return ticket;
        }
    }

    public void EndUnlock(long ticket)
    {
        lock (running)
        {
            running.Remove(ticket);
        }
    }

    /// <summary>
    /// Holds <paramref name="keys"/> for the session, replacing (and disposing) keys it held before. False, with the keys
    /// disposed, when the session or the account was locked after <paramref name="ticket"/> was taken.
    /// </summary>
    public bool Store(Guid sessionId, Guid userId, UnlockedKeys keys, long ticket)
    {
        var entry = new VaultEntry(userId, keys, time.GetUtcNow(), ticket);
        VaultEntry? replaced = null;

        // The check and the swap are one step under the gate that locks also take, so a refused store never touches
        // the session's entry, and an unlock that started earlier never replaces keys of one that started later.
        lock (running)
        {
            var newer = entries.TryGetValue(sessionId, out var current) && current.Ticket > ticket;
            if (newer || LockedSince(sessionId, userId, ticket))
            {
                keys.Dispose();
                return false;
            }

            if (current is not null)
            {
                replaced = current;
            }

            entries[sessionId] = entry;
        }

        if (replaced is not null)
        {
            End(replaced);
        }

        return true;
    }

    /// <summary>
    /// Runs <paramref name="use"/> with the session's keys if they are unlocked and belong to <paramref name="userId"/>,
    /// and counts as activity. The keys must not be kept beyond the call.
    /// </summary>
    /// <typeparam name="T">The result of the use.</typeparam>
    public bool TryUse<T>(Guid sessionId, Guid userId, Func<UnlockedKeys, T> use, out T? result)
    {
        result = default;
        if (!entries.TryGetValue(sessionId, out var entry) || entry.UserId != userId)
        {
            return false;
        }

        lock (entry)
        {
            if (entry.Disposed || IsOver(entry, time.GetUtcNow()))
            {
                return false;
            }

            entry.LastUsedAt = time.GetUtcNow();
            result = use(entry.Keys);
            return true;
        }
    }

    /// <summary>Whether the session holds its keys. Asking is not activity, so polling cannot keep keys alive.</summary>
    public bool IsUnlocked(Guid sessionId, Guid userId) => Peek(sessionId, userId) is not null;

    /// <summary>Whether the session is unlocked and its passphrase was typed within <see cref="StepUpWindow"/>.</summary>
    public bool HasRecentPassphrase(Guid sessionId, Guid userId) =>
        Peek(sessionId, userId) is { } unlockedAt && time.GetUtcNow() - unlockedAt < StepUpWindow;

    /// <summary>Ends the entries of every session of the account and refuses its unlocks still running, after its keys are gone.</summary>
    public void LockUser(Guid userId) => LockOthers(userId, Guid.Empty);

    /// <summary>
    /// Ends the entries of the account's other sessions, after a change their keys do not reflect, and refuses every
    /// unlock of the account that started before (in any session, this one included).
    /// </summary>
    public void LockOthers(Guid userId, Guid sessionId)
    {
        lock (running)
        {
            accountLocks[userId] = Interlocked.Increment(ref tickets);
        }

        foreach (var (other, entry) in entries)
        {
            if (entry.UserId == userId && other != sessionId)
            {
                Lock(other);
            }
        }
    }

    /// <summary>Ends the session's entry, if it has one, and refuses unlocks of the session that are still running.</summary>
    public void Lock(Guid sessionId)
    {
        VaultEntry? entry;
        lock (running)
        {
            locks[sessionId] = Interlocked.Increment(ref tickets);
            entries.TryRemove(sessionId, out entry);
        }

        if (entry is not null)
        {
            End(entry);
        }
    }

    /// <summary>Ends entries past their idle or absolute end, and forgets locks no running unlock predates.</summary>
    public void Sweep()
    {
        var now = time.GetUtcNow();
        foreach (var (sessionId, entry) in entries)
        {
            bool over;
            lock (entry)
            {
                over = IsOver(entry, now);
            }

            if (over && entries.TryRemove(new KeyValuePair<Guid, VaultEntry>(sessionId, entry)))
            {
                End(entry);
            }
        }

        lock (running)
        {
            var oldest = running.Count == 0 ? long.MaxValue : running.Min;
            foreach (var (sessionId, locked) in locks)
            {
                if (locked < oldest)
                {
                    locks.TryRemove(new KeyValuePair<Guid, long>(sessionId, locked));
                }
            }

            foreach (var (userId, locked) in accountLocks)
            {
                if (locked < oldest)
                {
                    accountLocks.TryRemove(new KeyValuePair<Guid, long>(userId, locked));
                }
            }
        }
    }

    /// <summary>The sessions that hold keys now, for the sweeper to check against the database.</summary>
    public IReadOnlyCollection<Guid> Sessions() => [.. entries.Keys];

    public void Dispose()
    {
        foreach (var sessionId in entries.Keys)
        {
            Lock(sessionId);
        }
    }

    private bool LockedSince(Guid sessionId, Guid userId, long ticket) =>
        (locks.TryGetValue(sessionId, out var locked) && locked > ticket)
        || (accountLocks.TryGetValue(userId, out var accountLocked) && accountLocked > ticket);

    private DateTimeOffset? Peek(Guid sessionId, Guid userId)
    {
        if (!entries.TryGetValue(sessionId, out var entry) || entry.UserId != userId)
        {
            return null;
        }

        lock (entry)
        {
            return entry.Disposed || IsOver(entry, time.GetUtcNow()) ? null : entry.UnlockedAt;
        }
    }

    private static void End(VaultEntry entry)
    {
        lock (entry)
        {
            entry.Disposed = true;
            entry.Keys.Dispose();
        }
    }

    private static bool IsOver(VaultEntry entry, DateTimeOffset now) =>
        now - entry.LastUsedAt >= IdleTimeout || now - entry.UnlockedAt >= MaxLifetime;
}
