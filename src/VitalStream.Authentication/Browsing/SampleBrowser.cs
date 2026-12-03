// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Payload;

namespace VitalStream.Authentication.Browsing;

/// <summary>
/// Reads an account's samples for its owner. Both reads need the session to be unlocked, the list of types too: which
/// kinds of data exist is health information. Plaintext leaves only in the returned values.
/// </summary>
public sealed class SampleBrowser(BoundContextFactory contexts, KeyVault vault)
{
    public const int MaxRows = 200;

    public const int MaxPayloadChars = 4096;

    /// <summary>
    /// The largest ciphertext a view loads and opens: 8 KiB of padded payload and the tag. A device may store far larger
    /// ones, and a view must not carry all of them out of the database.
    /// </summary>
    public const int MaxCiphertextBytes = (8 * 1024) + SamplePayloadCipher.TagSize;

    public static readonly TimeSpan TypesTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The types the account holds live samples of, or null when the session is locked. It groups all of them, so the
    /// caller charges each call to a rate limit, and it may take at most <see cref="TypesTimeout"/>
    /// (<see cref="TimeoutException"/> after that).
    /// </summary>
    public async Task<IReadOnlyList<SampleTypeSummary>?> TypesAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        if (!vault.IsUnlocked(sessionId, userId))
        {
            return null;
        }

        await using var outer = contexts.For(userId);
        try
        {
            return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var context = contexts.For(userId);
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                await context.Database.ExecuteSqlAsync(
                    $"SELECT set_config('statement_timeout', {(long)TypesTimeout.TotalMilliseconds + "ms"}, true)", cancellationToken);
                var types = await Live(context, userId)
                    .GroupBy(s => s.Type)
                    .Select(g => new { Type = g.Key, Count = g.Count(), First = g.Min(s => s.StartUs), Last = g.Max(s => s.StartUs), Uploaded = g.Max(s => s.UploadedAt) })
                    .OrderBy(t => t.Type)
                    .ToListAsync(cancellationToken);
                return (IReadOnlyList<SampleTypeSummary>)[.. types.Select(t => new SampleTypeSummary(t.Type, t.Count, t.First, t.Last, t.Uploaded))];
            });
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && PostgresErrors.Is(exception, PostgresErrors.QueryCanceled))
        {
            throw new TimeoutException("The list of sample types took too long.", exception);
        }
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
        var rows = await Rows(context, userId, query).ToListAsync(cancellationToken);
        var shown = rows.Take(MaxRows).Reverse().ToList();
        var keyIds = shown.Where(s => !s.TooLarge).Select(s => s.DataKeyId).Distinct().ToList();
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

    /// <summary>
    /// The query of a view, newest first, <paramref name="take"/> rows (one to spare by default): only the needed columns, and the database itself keeps
    /// back every ciphertext above <see cref="MaxCiphertextBytes"/>.
    /// </summary>
    public static IQueryable<SampleRow> Rows(VitalStreamDbContext context, Guid userId, SampleQuery query, int take = MaxRows + 1)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(query);
        return Live(context, userId)
            .Where(s => s.Type == query.Type && s.StartUs >= query.FromUs && s.StartUs < query.BeforeUs)
            .Where(s => query.AfterUuid == null || s.StartUs < query.AfterUs || (s.StartUs == query.AfterUs && s.Uuid.CompareTo(query.AfterUuid.Value) > 0))
            .OrderByDescending(s => s.StartUs).ThenBy(s => s.Uuid)
            .Take(take)
            .Select(s => new SampleRow(
                s.Uuid,
                s.Type,
                s.StartUs,
                s.EndUs,
                s.SourceId,
                s.PayloadVersion,
                s.DataKeyId,
                s.Nonce,
                s.Ciphertext!.Length <= MaxCiphertextBytes ? s.Ciphertext : null,
                s.Ciphertext!.Length > MaxCiphertextBytes));
    }

    private static IQueryable<Sample> Live(VitalStreamDbContext context, Guid userId) =>
        context.Samples.AsNoTracking().Where(s => s.UserId == userId && s.DeletedAt == null && s.Ciphertext != null);
}
