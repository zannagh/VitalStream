// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Browsing;

/// <summary>
/// Reads an account's samples for its owner. Both reads need the session to be unlocked, the list of types too: which
/// kinds of data exist is health information. Plaintext leaves only in the returned values.
/// </summary>
public sealed class SampleBrowser(BoundContextFactory contexts, KeyVault vault)
{
    public const int MaxRows = 200;

    public const int MaxPayloadChars = 4096;

    /// <summary>The types the account holds live samples of, or null when the session is locked.</summary>
    public async Task<IReadOnlyList<SampleTypeSummary>?> TypesAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        if (!vault.IsUnlocked(sessionId, userId))
        {
            return null;
        }

        await using var context = contexts.For(userId);
        var types = await Live(context, userId)
            .GroupBy(s => s.Type)
            .Select(g => new { Type = g.Key, Count = g.Count(), First = g.Min(s => s.StartUs), Last = g.Max(s => s.StartUs) })
            .OrderBy(t => t.Type)
            .ToListAsync(cancellationToken);
        return [.. types.Select(t => new SampleTypeSummary(t.Type, t.Count, t.First, t.Last))];
    }

    /// <summary>The newest <see cref="MaxRows"/> matching samples, or null when the session is locked.</summary>
    public async Task<DecryptedSamples?> ReadAsync(
        Guid userId,
        Guid sessionId,
        SampleQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!vault.IsUnlocked(sessionId, userId))
        {
            return null;
        }

        await using var context = contexts.For(userId);
        var rows = await Live(context, userId)
            .Where(s => s.Type == query.Type && s.StartUs >= query.FromUs && s.StartUs < query.BeforeUs)
            .OrderByDescending(s => s.StartUs).ThenBy(s => s.Uuid)
            .Take(MaxRows + 1)
            .ToListAsync(cancellationToken);
        var shown = rows.Take(MaxRows).Reverse().ToList();
        var keyIds = shown.Select(s => s.DataKeyId).Distinct().ToList();
        var dataKeys = await context.DataKeys.AsNoTracking()
            .Where(k => k.UserId == userId && keyIds.Contains(k.Id))
            .ToDictionaryAsync(k => k.Id, cancellationToken);
        var open = vault.TryUse(
            sessionId,
            userId,
            keys =>
            {
                using var decryption = new SampleDecryption(userId, keys, dataKeys);
                return shown.Select(decryption.Read).ToList();
            },
            out var samples);
        return open ? new DecryptedSamples(samples!, rows.Count > MaxRows) : null;
    }

    private static IQueryable<Sample> Live(VitalStreamDbContext context, Guid userId) =>
        context.Samples.AsNoTracking().Where(s => s.UserId == userId && s.DeletedAt == null && s.Ciphertext != null);
}
