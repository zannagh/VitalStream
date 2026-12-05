// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;

namespace VitalStream.Client.Webhooks;

/// <summary>Finished message ids in memory, for one process. Several instances need a shared store instead.</summary>
public sealed class MemorySeenDeliveries(TimeProvider? time = null) : ISeenDeliveries
{
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> seen = new();
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    /// <inheritdoc/>
    public bool Contains(Guid deliveryId) =>
        seen.TryGetValue(deliveryId, out var until) && until > clock.GetUtcNow();

    /// <inheritdoc/>
    public void Add(Guid deliveryId, DateTimeOffset until)
    {
        var now = clock.GetUtcNow();
        foreach (var (id, expiry) in seen)
        {
            if (expiry <= now)
            {
                seen.TryRemove(id, out _);
            }
        }

        seen[deliveryId] = until;
    }
}
