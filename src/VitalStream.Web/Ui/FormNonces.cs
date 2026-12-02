// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace VitalStream.Web.Ui;

/// <summary>
/// One-time form numbers for actions that must not run twice: a form carries a number issued for its session when the
/// page was drawn, and the handler spends it. A refresh that sends the same form again finds it spent, so a second
/// credential is not made. Held in memory only (a restart means loading the page again), bound to the session, and
/// forgotten after <see cref="Lifetime"/>.
/// </summary>
public sealed class FormNonces(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    private const int MaxHeld = 4096;

    private readonly ConcurrentDictionary<string, (Guid Session, DateTimeOffset Expires)> held = new(StringComparer.Ordinal);

    public string Issue(Guid sessionId)
    {
        var now = time.GetUtcNow();
        if (held.Count >= MaxHeld)
        {
            foreach (var old in held.Where(e => e.Value.Expires <= now).Select(e => e.Key).ToList())
            {
                held.TryRemove(old, out _);
            }
        }

        var nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        held[nonce] = (sessionId, now + Lifetime);
        return nonce;
    }

    /// <summary>True once for a number issued to this session and not yet expired.</summary>
    public bool TrySpend(Guid sessionId, string? nonce) =>
        nonce is not null
        && held.TryRemove(nonce, out var entry)
        && entry.Session == sessionId
        && entry.Expires > time.GetUtcNow();

    public override string ToString() => nameof(FormNonces);
}
