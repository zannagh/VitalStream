// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;

namespace VitalStream.Web.Limits;

/// <summary>
/// A fixed window of <c>permits</c> per client key, tracking at most <c>maxClients</c> keys so memory stays bounded.
/// A client brings its keys finest first (<see cref="ClientKey"/>). A key already tracked is used. A new key gets a
/// window only while the table has room for its level: the finest level may fill 80% of it, the next 90%, the coarsest
/// all of it. Expired windows are swept (at most once a second) when that runs out. Past that, the oldest tracked
/// window is evicted (in order of creation) and the new client gets a window at its coarsest key, so a flood from one
/// large IPv6 allocation still ends up in one /32 window. There is no shared overflow window: a flood of new addresses
/// cannot lock out every other new client, at the price of resetting the counts of the oldest clients.
/// </summary>
public sealed class ClientLimiter(int permits, TimeSpan window, int maxClients, TimeProvider time)
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(1);

    // Created is a stamp given when the key's window is made; a rollover keeps it, a key swept and made again gets a new one.
    private readonly ConcurrentDictionary<string, (DateTimeOffset Start, int Count, long Created)> windows = new(StringComparer.Ordinal);

    // Keys with their stamp in order of creation, for eviction. An entry whose stamp no longer matches (the key was
    // swept, maybe made again later) is skipped, so a recreated key is evicted by its new position, not its old one.
    private readonly ConcurrentQueue<(string Key, long Created)> created = new();

    private long stamps;

    private DateTimeOffset lastSweep = DateTimeOffset.MinValue;

    public int Permits => permits;

    /// <summary>Gets the number of keys tracked now.</summary>
    public int TrackedClients => windows.Count;

    /// <summary>Takes one permit; false when the client's window is used up.</summary>
    public bool TryAcquire(IReadOnlyList<string> keys) => Take(Resolve(keys), time.GetUtcNow(), 1);

    /// <summary>Takes <paramref name="cost"/> permits at once, or none; false when the window has fewer left.</summary>
    public bool TryAcquire(IReadOnlyList<string> keys, int cost)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cost);
        return Take(Resolve(keys), time.GetUtcNow(), cost);
    }

    /// <summary>Whether the client's window has a permit left, without taking it.</summary>
    public bool HasPermit(IReadOnlyList<string> keys)
    {
        var key = keys.FirstOrDefault(windows.ContainsKey);
        var now = time.GetUtcNow();
        return key is null || !windows.TryGetValue(key, out var current) || now - current.Start >= window || current.Count < permits;
    }

    /// <summary>The key whose window this client draws from: see the class summary.</summary>
    public string Resolve(IReadOnlyList<string> keys)
    {
        foreach (var key in keys)
        {
            if (windows.ContainsKey(key))
            {
                return key;
            }
        }

        var free = FreeLevel(keys);
        if (free is null)
        {
            Sweep(time.GetUtcNow());
            free = FreeLevel(keys);
        }

        if (free is not null)
        {
            return free;
        }

        EvictOldest();
        return keys[^1];
    }

    private string? FreeLevel(IReadOnlyList<string> keys)
    {
        for (var level = 0; level < keys.Count; level++)
        {
            var share = 1.0 - (0.1 * (keys.Count - 1 - level));
            if (windows.Count < maxClients * share)
            {
                return keys[level];
            }
        }

        return null;
    }

    private bool Take(string key, DateTimeOffset now, int cost)
    {
        var granted = false;
        windows.AddOrUpdate(
            key,
            _ =>
            {
                granted = cost <= permits;
                var stamp = Interlocked.Increment(ref stamps);
                created.Enqueue((key, stamp));
                return (now, granted ? cost : 0, stamp);
            },
            (_, current) =>
            {
                var expired = now - current.Start >= window;
                var used = expired ? 0 : current.Count;
                granted = used + cost <= permits;
                return (expired ? now : current.Start, used + (granted ? cost : 0), current.Created);
            });
        return granted;
    }

    private void EvictOldest()
    {
        lock (created)
        {
            if (created.Count > 2 * maxClients)
            {
                // Swept keys pile up in the queue; rebuild it from what is tracked, oldest window first.
                created.Clear();
                foreach (var (key, value) in windows.OrderBy(w => w.Value.Created))
                {
                    created.Enqueue((key, value.Created));
                }
            }

            while (created.TryDequeue(out var oldest))
            {
                // Retried while the window is still the one queued but changed its count meanwhile.
                while (windows.TryGetValue(oldest.Key, out var value) && value.Created == oldest.Created)
                {
                    if (windows.TryRemove(new KeyValuePair<string, (DateTimeOffset, int, long)>(oldest.Key, value)))
                    {
                        return;
                    }
                }
            }
        }
    }

    private void Sweep(DateTimeOffset now)
    {
        lock (windows)
        {
            if (now - lastSweep < SweepInterval)
            {
                return;
            }

            lastSweep = now;
        }

        foreach (var (key, entry) in windows)
        {
            if (now - entry.Start >= window)
            {
                windows.TryRemove(key, out _);
            }
        }
    }
}
