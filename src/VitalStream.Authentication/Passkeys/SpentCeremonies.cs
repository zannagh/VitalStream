// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// Ids of ceremonies that were already presented for finishing, until they would have expired anyway, so a sealed handle
/// works once. Only finishes with a valid, unexpired, cookie-bound handle get here. When full, expired ids are swept (at
/// most once a second); if that frees nothing, finishing fails closed until ids expire.
/// </summary>
/// <remarks>
/// Failing closed is deliberate and is a denial-of-service residual: a client that starts and finishes ceremonies faster
/// than <see cref="Capacity"/> per ceremony lifetime (from many addresses, past the per-client limits) blocks every
/// sign-in and registration for up to that lifetime. Failing open instead would let a sealed handle be replayed.
/// </remarks>
public sealed class SpentCeremonies(TimeProvider time)
{
    public const int Capacity = 100_000;

    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> spent = new();

    private DateTimeOffset lastSweep = DateTimeOffset.MinValue;

    /// <summary>True the first time an id is presented; false if it was spent before or there is no room.</summary>
    public bool TrySpend(Guid id, DateTimeOffset expiresAt)
    {
        if (spent.Count >= Capacity)
        {
            Sweep(time.GetUtcNow());
            if (spent.Count >= Capacity)
            {
                return false;
            }
        }

        return spent.TryAdd(id, expiresAt);
    }

    private void Sweep(DateTimeOffset now)
    {
        lock (spent)
        {
            if (now - lastSweep < SweepInterval)
            {
                return;
            }

            lastSweep = now;
        }

        foreach (var (key, until) in spent)
        {
            if (now >= until)
            {
                spent.TryRemove(key, out _);
            }
        }
    }
}
