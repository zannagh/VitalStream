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

    /// <summary>Too many of the credential's writes (or of its restricted-type writes) still wait for the phone.</summary>
    TooManyPending,

    /// <summary>The owner muted this consumer on the phone.</summary>
    Muted,

    /// <summary>For a delete: no live sample with that id was written by this credential.</summary>
    NotFound,

    /// <summary>The account's phone holds the keys, and the write carries no signature of the client's own.</summary>
    Unsigned,

    /// <summary>The account's phone holds the keys and has not approved this client to write this type (no write grant in force).</summary>
    NotApproved,

    /// <summary>The client's signature does not verify over this write, or was not made within five minutes of the server's clock.</summary>
    BadSignature,

    /// <summary>The account's keys could not be vouched for (the database holds an older manifest than this server signed).</summary>
    Unanchored,
}
