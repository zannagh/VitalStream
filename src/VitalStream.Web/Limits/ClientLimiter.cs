// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;

namespace VitalStream.Web.Limits;

/// <summary>
/// A fixed window of <c>permits</c> per client key. At most <c>maxClients</c> keys are tracked: when that many are live,
/// expired windows are swept (at most once a second) and, if none can go, new clients share one overflow window. Memory
/// stays bounded however many addresses a flood comes from; the price is that, during such a flood, new clients are
/// limited together.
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

    /// <summary>Takes one permit for <paramref name="client"/>; false when its window is used up.</summary>
    public bool TryAcquire(string client)
    {
        var now = time.GetUtcNow();
        if (!windows.ContainsKey(client) && windows.Count >= maxClients)
        {
            Sweep(now);
            if (windows.Count >= maxClients)
            {
                client = Overflow;
            }
        }

        var granted = false;
        windows.AddOrUpdate(
            client,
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
