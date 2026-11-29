// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Writes;

/// <summary>What became of a request to queue a write.</summary>
public enum WriteOutcome
{
    /// <summary>A new write was queued.</summary>
    Queued,

    /// <summary>The same idempotency key with the same request: the earlier write is returned.</summary>
    Repeated,

    /// <summary>The type is blocked, read-only or not supported, or the value, unit or times are out of range.</summary>
    Invalid,

    /// <summary>The credential may not write this type, or may not write at all.</summary>
    Forbidden,

    /// <summary>The idempotency key was used for a different request.</summary>
    KeyReused,

    /// <summary>The account has no phone that could apply it.</summary>
    NoDevice,

    /// <summary>The credential's daily write budget is used up.</summary>
    OverBudget,

    /// <summary>The account's keys could not be vouched for (the database holds an older manifest than this server signed).</summary>
    Unanchored,
}
