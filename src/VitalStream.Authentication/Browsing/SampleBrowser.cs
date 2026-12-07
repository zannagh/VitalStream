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

    /// <summary>The largest ciphertext <see cref="ReadWholeAsync"/> opens: a sample of the server's 64 KiB limit and the tag.</summary>
    public const int MaxWholeCiphertextBytes = (64 * 1024) + SamplePayloadCipher.TagSize;

    /// <summary>The most rows <see cref="ReadWholeAsync"/> opens: one full series, its summary and its 64 chunks.</summary>
    public const int MaxWholeRows = 65;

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

        return await TimedAsync(
            userId,
            async context =>
            {
                var types = await Live(context.Samples, userId)
                    .GroupBy(s => s.Type)
                    .Select(g => new { Type = g.Key, Count = g.Count(), First = g.Min(s => s.StartUs), Last = g.Max(s => s.StartUs), Uploaded = g.Max(s => s.UploadedAt) })
                    .OrderBy(t => t.Type)
                    .ToListAsync(cancellationToken);
                return (IReadOnlyList<SampleTypeSummary>)[.. types.Select(t => new SampleTypeSummary(t.Type, t.Count, t.First, t.Last, t.Uploaded))];
            },
            "The list of sample types took too long.",
            cancellationToken);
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
        return await OpenAsync(context, userId, sessionId, shown, cancellationToken) is { } samples
            ? new DecryptedSamples(samples, rows.Count > MaxRows)
            : null;
    }

    /// <summary>
    /// Like <see cref="ReadAsync"/>, but the newest <paramref name="take"/> samples with their whole payloads, up to
    /// <see cref="MaxWholeCiphertextBytes"/> each (a workout route's chunks are larger than a view's limit), and at most
    /// <see cref="MaxWholeRows"/> of them, as every row may carry that much.
    /// </summary>
    public async Task<DecryptedSamples?> ReadWholeAsync(
        Guid userId,
        Guid sessionId,
        SampleQuery query,
        int take,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!vault.IsUnlocked(sessionId, userId))
        {
            return null;
        }

        take = Math.Clamp(take, 1, MaxWholeRows);
        await using var context = contexts.For(userId);
        var rows = await Newest(Live(context.Samples, userId), query, take + 1, MaxWholeCiphertextBytes).ToListAsync(cancellationToken);
        var shown = rows.Take(take).Reverse().ToList();
        return await OpenAsync(context, userId, sessionId, shown, cancellationToken, int.MaxValue) is { } samples
            ? new DecryptedSamples(samples, rows.Count > take)
            : null;
    }

    /// <summary>
    /// The newest live sample of each of <paramref name="types"/> that has one, by type, or null when the session is
    /// locked, also when it was locked meanwhile. One index lookup per type, in one query, which still steps over deleted
    /// rows, so it too may take at most <see cref="TypesTimeout"/> (<see cref="TimeoutException"/> after that).
    /// </summary>
    public async Task<IReadOnlyDictionary<string, DecryptedSample>?> NewestOfEachAsync(
        Guid userId,
        Guid sessionId,
        IReadOnlyCollection<string> types,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(types);
        if (!vault.IsUnlocked(sessionId, userId))
        {
            return null;
        }

        string[] wanted = [.. types];
        var rows = await TimedAsync(
            userId,
            timed => NewestRows(timed, userId, wanted).ToListAsync(cancellationToken),
            "The newest sample of each type took too long.",
            cancellationToken);
        await using var context = contexts.For(userId);
        return await OpenAsync(context, userId, sessionId, rows, cancellationToken) is { } samples
            ? rows.Zip(samples).ToDictionary(p => p.First.Type, p => p.Second, StringComparer.Ordinal)
            : null;
    }

    /// <summary>
    /// When the newest live sample of a type starting before <paramref name="beforeUs"/> starts, without a time when there is none. Null
    /// when the session is locked, also when it was locked meanwhile. Opens no payload.
    /// </summary>
    public async Task<NewestSample?> NewestStartAsync(Guid userId, Guid sessionId, string type, long beforeUs, CancellationToken cancellationToken)
    {
        if (!vault.IsUnlocked(sessionId, userId))
        {
            return null;
        }

        await using var context = contexts.For(userId);
        var start = await Live(context.Samples, userId)
            .Where(s => s.Type == type && s.StartUs < beforeUs)
            .OrderByDescending(s => s.StartUs)
            .Select(s => (long?)s.StartUs)
            .FirstOrDefaultAsync(cancellationToken);
        return vault.IsUnlocked(sessionId, userId) ? new NewestSample(start) : null;
    }

    /// <summary>
    /// The query of a view, newest first, <paramref name="take"/> rows (one to spare by default): only the needed columns,
    /// and the database itself keeps back every ciphertext above <see cref="MaxCiphertextBytes"/>.
    /// </summary>
    public static IQueryable<SampleRow> Rows(VitalStreamDbContext context, Guid userId, SampleQuery query, int take = MaxRows + 1)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(query);
        return Newest(Live(context.Samples, userId), query, take);
    }

    /// <summary>
    /// Like <see cref="Rows"/>, of only those samples of the query that started before <paramref name="atUs"/> and still
    /// run at it, found by the span index (it matches the <c>ApiReadIndexes</c> migration), so older history is not walked.
    /// </summary>
    public static IQueryable<SampleRow> RunningRows(VitalStreamDbContext context, Guid userId, long atUs, SampleQuery query, int take)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(query);
        var running = context.Samples.FromSql($"SELECT * FROM samples WHERE numrange(start_us::numeric, end_us::numeric, '()') @> {atUs}::numeric");
        return Newest(Live(running, userId), query, take);
    }

    // A read in a transaction of its own that the database ends after TypesTimeout.
    private async Task<T> TimedAsync<T>(
        Guid userId,
        Func<VitalStreamDbContext, Task<T>> read,
        string tooSlow,
        CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        try
        {
            return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var context = contexts.For(userId);
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                await context.Database.ExecuteSqlAsync(
                    $"SELECT set_config('statement_timeout', {(long)TypesTimeout.TotalMilliseconds + "ms"}, true)", cancellationToken);
                return await read(context);
            });
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && PostgresErrors.Is(exception, PostgresErrors.QueryCanceled))
        {
            throw new TimeoutException(tooSlow, exception);
        }
    }

    // The rows opened with the session's keys, in their order; null when the session is locked by now.
    private async Task<IReadOnlyList<DecryptedSample>?> OpenAsync(
        VitalStreamDbContext context,
        Guid userId,
        Guid sessionId,
        IReadOnlyList<SampleRow> shown,
        CancellationToken cancellationToken,
        int maxChars = MaxPayloadChars)
    {
        var keyIds = shown.Where(s => !s.TooLarge).Select(s => s.DataKeyId).Distinct().ToList();
        var dataKeys = await context.DataKeys.AsNoTracking()
            .Where(k => k.UserId == userId && keyIds.Contains(k.Id))
            .ToDictionaryAsync(k => k.Id, cancellationToken);

        // Only keys that are the account's current server keys open anything: none after a move to phone keys.
        var user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        var open = vault.TryUse(
            sessionId,
            userId,
            keys =>
            {
                if (!keys.AreCurrentFor(user))
                {
                    return null;
                }

                using var decryption = new SampleDecryption(userId, keys, dataKeys, maxChars);
                return shown.Select(decryption.Read).ToList();
            },
            out var samples);
        return open ? samples : null;
    }

    private static IQueryable<SampleRow> NewestRows(VitalStreamDbContext context, Guid userId, string[] types)
    {
        var newest = context.Samples.FromSql(
            $"""
            SELECT newest.* FROM unnest({types}) AS wanted(name) CROSS JOIN LATERAL (
                SELECT * FROM samples
                WHERE user_id = {userId} AND type = wanted.name AND deleted_at IS NULL AND ciphertext IS NOT NULL
                ORDER BY start_us DESC LIMIT 1) AS newest
            """);
        return Columns(Live(newest, userId));
    }

    private static IQueryable<SampleRow> Newest(IQueryable<Sample> samples, SampleQuery query, int take, int maxBytes = MaxCiphertextBytes) =>
        Columns(samples
            .Where(s => s.Type == query.Type && s.StartUs >= query.FromUs && s.StartUs < query.BeforeUs)
            .Where(s => query.AfterUuid == null || s.StartUs < query.AfterUs || (s.StartUs == query.AfterUs && s.Uuid.CompareTo(query.AfterUuid.Value) > 0))
            .OrderByDescending(s => s.StartUs).ThenBy(s => s.Uuid)
            .Take(take), maxBytes);

    private static IQueryable<SampleRow> Columns(IQueryable<Sample> samples, int maxBytes = MaxCiphertextBytes) =>
        samples.Select(s => new SampleRow(
            s.Uuid,
            s.Type,
            s.StartUs,
            s.EndUs,
            s.SourceId,
            s.PayloadVersion,
            s.DataKeyId,
            s.Nonce,
            s.Ciphertext!.Length <= maxBytes ? s.Ciphertext : null,
            s.Ciphertext!.Length > maxBytes));

    private static IQueryable<Sample> Live(IQueryable<Sample> samples, Guid userId) =>
        samples.AsNoTracking().Where(s => s.UserId == userId && s.DeletedAt == null && s.Ciphertext != null);
}
