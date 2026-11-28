// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Account setups waiting for the recovery code to be confirmed, one per account (a newer one replaces it), held in this
/// process for <see cref="Lifetime"/>. After <see cref="MaxConfirmations"/> wrong answers the setup is dropped and has
/// to start again with a new code. Nothing here is persisted, so a restart only drops setups in progress.
/// </summary>
public sealed class PendingSetups(TimeProvider time) : IDisposable
{
    public const int MaxConfirmations = 5;

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<Guid, PendingSetup> pending = new();

    public void Add(PreparedSetup setup, string name, string consentVersion)
    {
        Sweep();
        var entry = new PendingSetup(setup, name, consentVersion, time.GetUtcNow());

        // Only a setup this call removed is disposed: one that Confirm removed first is being saved.
        while (!pending.TryAdd(setup.UserId, entry))
        {
            if (pending.TryRemove(setup.UserId, out var old))
            {
                lock (old)
                {
                    old.Setup.Dispose();
                }
            }
        }
    }

    /// <summary>
    /// Checks the typed last group. On a match the setup is handed over (removed, so only one caller saves it) and the
    /// caller disposes it; otherwise null, and <paramref name="dropped"/> says whether nothing is pending any more.
    /// </summary>
    public PendingSetup? Confirm(Guid userId, string? lastGroup, out bool dropped)
    {
        dropped = true;
        Sweep();
        if (!pending.TryGetValue(userId, out var entry))
        {
            return null;
        }

        lock (entry)
        {
            if (time.GetUtcNow() - entry.CreatedAt < Lifetime && entry.Setup.ConfirmLastGroup(lastGroup))
            {
                return pending.TryRemove(new KeyValuePair<Guid, PendingSetup>(userId, entry)) ? entry : null;
            }

            dropped = time.GetUtcNow() - entry.CreatedAt >= Lifetime || entry.Setup.FailedConfirmations >= MaxConfirmations;
            if (dropped && pending.TryRemove(new KeyValuePair<Guid, PendingSetup>(userId, entry)))
            {
                entry.Setup.Dispose();
            }

            return null;
        }
    }

    public void Dispose()
    {
        foreach (var entry in pending.Values)
        {
            entry.Setup.Dispose();
        }

        pending.Clear();
    }

    /// <summary>Drops and disposes setups older than <see cref="Lifetime"/>.</summary>
    public void Sweep()
    {
        var now = time.GetUtcNow();
        foreach (var (userId, entry) in pending)
        {
            if (now - entry.CreatedAt >= Lifetime && pending.TryRemove(new KeyValuePair<Guid, PendingSetup>(userId, entry)))
            {
                entry.Setup.Dispose();
            }
        }
    }
}
