// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Writes;

/// <summary>What became of a phone's report on a write.</summary>
public enum AckOutcome
{
    /// <summary>Recorded, or the same report was already recorded.</summary>
    Recorded,

    /// <summary>This phone may not get writes: not active, or not recorded with its key in the device grant file.</summary>
    Forbidden,

    /// <summary>No such write for this phone.</summary>
    NotFound,

    /// <summary>The write was never fetched, expired, or already has a different report.</summary>
    Conflict,

    /// <summary>The report does not fit the write (a create without a sample UUID, a delete with one, no reason).</summary>
    Invalid,
}
