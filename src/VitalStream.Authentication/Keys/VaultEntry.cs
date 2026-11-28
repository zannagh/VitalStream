// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>One session's unlocked keys in the <see cref="KeyVault"/>. Fields change only under a lock on the entry.</summary>
internal sealed class VaultEntry(Guid userId, UnlockedKeys keys, DateTimeOffset now, long ticket)
{
    public Guid UserId { get; } = userId;

    public UnlockedKeys Keys { get; } = keys;

    /// <summary>Gets the ticket of the unlock that stored the keys; a store with an older ticket never replaces them.</summary>
    public long Ticket { get; } = ticket;

    /// <summary>Gets when the passphrase was typed: every unlock, also a re-entry for step-up, stores a new entry.</summary>
    public DateTimeOffset UnlockedAt { get; } = now;

    public DateTimeOffset LastUsedAt { get; set; } = now;

    public bool Disposed { get; set; }

    public override string ToString() => nameof(VaultEntry);
}
