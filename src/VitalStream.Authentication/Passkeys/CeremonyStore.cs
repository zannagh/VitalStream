// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// Server-side state of WebAuthn ceremonies in progress, held in memory (one replica). The browser gets only a random
/// handle. A ceremony can be taken once: a second attempt with the same challenge finds nothing. Entries expire after
/// <see cref="Lifetime"/>, and at most <see cref="Capacity"/> are kept, so a flood of unfinished ceremonies cannot exhaust
/// memory (it only stops new sign-ins until they expire; rate limits keep one client from getting there).
/// </summary>
public sealed class CeremonyStore(TimeProvider time)
{
    public const int Capacity = 10_000;

    /// <summary>128 bits.</summary>
    public const int HandleBytes = 16;

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, (object State, DateTimeOffset ExpiresAt)> entries =
        new(StringComparer.Ordinal);

    /// <summary>Stores a ceremony and returns its handle, or null when the store is full.</summary>
    public string? Begin(object state)
    {
        var now = time.GetUtcNow();
        RemoveExpired(now);
        if (entries.Count >= Capacity)
        {
            return null;
        }

        var handle = SecretTokens.New(HandleBytes);
        entries[handle] = (state, now + Lifetime);
        return handle;
    }

    /// <summary>Removes and returns the ceremony, or null if it is unknown, expired, already taken or of another kind.</summary>
    /// <typeparam name="T">The kind of ceremony expected.</typeparam>
    public T? Take<T>(string? handle)
        where T : class
    {
        if (handle is null || !entries.TryRemove(handle, out var entry) || time.GetUtcNow() >= entry.ExpiresAt)
        {
            return null;
        }

        return entry.State as T;
    }

    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (var (handle, entry) in entries)
        {
            if (now >= entry.ExpiresAt)
            {
                entries.TryRemove(handle, out _);
            }
        }
    }
}
