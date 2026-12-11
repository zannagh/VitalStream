// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// The moves from server keys to phone keys the anchor recorded (docs/phone-keys.md): moved for good once the phone's
/// change 2 was committed (<see cref="AnchorEntry.MovedAtCounter"/>). No new move starts any more; a database writer
/// cannot invent one, because the anchor never saw it.
/// </summary>
public sealed partial class ManifestAnchors
{
    /// <summary>Whether the account moved to phone keys through this server; for good, until a reset.</summary>
    public bool IsMoved(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId) is { MovedAtCounter: not null };
        }
    }

    /// <summary>The counter of the last server manifest when the account moved to phone keys; null while it has not.</summary>
    public long? MovedAtCounterOf(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.MovedAtCounter;
        }
    }
}
