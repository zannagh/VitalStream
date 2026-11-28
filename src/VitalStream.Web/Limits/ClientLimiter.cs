// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;

namespace VitalStream.Web.Limits;

/// <summary>
/// A fixed window of <c>permits</c> per client key, tracking at most <c>maxClients</c> keys so memory stays bounded.
/// A client brings its keys finest first (<see cref="ClientKey"/>). A key already tracked is used. A new key gets a
/// window only while the table has room for its level: the finest level may fill 80% of it, the next 90%, the coarsest
/// all of it. Expired windows are swept (at most once a second) when that runs out. Past that, new clients share one
/// overflow window; clients already tracked keep theirs.
/// </summary>
public sealed class ClientLimiter(int permits, TimeSpan window, int maxClients, TimeProvider time)
{
    public const string Overflow = "(overflow)";

    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<string, (DateTimeOffset Start, int Count)> windows = new(StringComparer.Ordinal);

    private DateTimeOffset lastSweep = DateTimeOffset.MinValue;

    public int Permits => permits;

    /// <summary>Gets the number of keys tracked now, the overflow window included.</summary>
    public int TrackedClients => windows.Count;

    /// <summary>Takes one permit; false when the client's window is used up.</summary>
    public bool TryAcquire(IReadOnlyList<string> keys) => Take(Resolve(keys), time.GetUtcNow());

    /// <summary>Whether the client's window has a permit left, without taking it.</summary>
    public bool HasPermit(IReadOnlyList<string> keys)
    {
        var key = keys.FirstOrDefault(windows.ContainsKey) ?? (windows.Count < maxClients ? keys[0] : Overflow);
        var now = time.GetUtcNow();
        return !windows.TryGetValue(key, out var current) || now - current.Start >= window || current.Count < permits;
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

        return free ?? Overflow;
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

    private bool Take(string key, DateTimeOffset now)
    {
        var granted = false;
        windows.AddOrUpdate(
            key,
            _ =>
            {
                granted = true;
                return (now, 1);
            },
            (_, current) =>
            {
                granted = now - current.Start >= window || current.Count < permits;
                return now - current.Start >= window ? (now, 1) : (current.Start, current.Count + (granted ? 1 : 0));
            });
        return granted;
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
