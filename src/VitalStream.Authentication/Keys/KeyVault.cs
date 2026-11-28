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

    /// <summary>How long a lock is remembered against unlocks that started before it; longer than any unlock runs.</summary>
    private static readonly TimeSpan LockMemory = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<Guid, VaultEntry> entries = new();

    private readonly ConcurrentDictionary<Guid, (long Ticket, DateTimeOffset At)> locks = new();

    private long tickets;

    public int Count => entries.Count;

    /// <summary>Takes a ticket before an unlock starts; <see cref="Store"/> refuses it if the session was locked since.</summary>
    public long BeginUnlock() => Interlocked.Increment(ref tickets);

    /// <summary>
    /// Holds <paramref name="keys"/> for the session, replacing (and disposing) keys it held before. False, with the keys
    /// disposed, when the session was locked after <paramref name="ticket"/> was taken.
    /// </summary>
    public bool Store(Guid sessionId, Guid userId, UnlockedKeys keys, long ticket)
    {
        var entry = new VaultEntry(userId, keys, time.GetUtcNow());
        if (LockedSince(sessionId, ticket))
        {
            keys.Dispose();
            return false;
        }

        entries.AddOrUpdate(sessionId, entry, (_, old) =>
        {
            End(old);
            return entry;
        });

        // A lock between the check and the store came after this unlock started: it wins.
        if (LockedSince(sessionId, ticket))
        {
            if (entries.TryRemove(new KeyValuePair<Guid, VaultEntry>(sessionId, entry)))
            {
                End(entry);
            }

            return false;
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

    /// <summary>Ends the session's entry, if it has one, and refuses unlocks of the session that are still running.</summary>
    public void Lock(Guid sessionId)
    {
        locks[sessionId] = (Interlocked.Increment(ref tickets), time.GetUtcNow());
        if (entries.TryRemove(sessionId, out var entry))
        {
            End(entry);
        }
    }

    /// <summary>Ends entries past their idle or absolute end, and forgets old locks.</summary>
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

        foreach (var (sessionId, locked) in locks)
        {
            if (now - locked.At >= LockMemory)
            {
                locks.TryRemove(new KeyValuePair<Guid, (long, DateTimeOffset)>(sessionId, locked));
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

    private bool LockedSince(Guid sessionId, long ticket) => locks.TryGetValue(sessionId, out var locked) && locked.Ticket > ticket;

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
