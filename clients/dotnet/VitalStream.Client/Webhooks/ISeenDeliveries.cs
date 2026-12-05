// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Webhooks;

/// <summary>Remembers finished message ids, so a repeat is answered without doing the work again.</summary>
public interface ISeenDeliveries
{
    /// <summary>Whether the id was finished and is still remembered.</summary>
    bool Contains(Guid deliveryId);

    /// <summary>Remembers the id until <paramref name="until"/>.</summary>
    void Add(Guid deliveryId, DateTimeOffset until);
}
