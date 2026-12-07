// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Data;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Browsing;

/// <summary>
/// Reads every sample of a range for its owner (those starting in it, then those running into it), newest first and a chunk at a time, in one read-only snapshot and within
/// <see cref="SampleRangeLimits"/>. Samples are opened as <see cref="SampleBrowser"/> opens them and handed to the
/// caller one by one; nothing of them is stored. Cancelling the token stops the read.
/// </summary>
public sealed class SampleRangeReader(BoundContextFactory contexts, KeyVault vault, SampleRangeLimits limits, TimeProvider time)
{
    /// <summary>
    /// Collects the samples that start in the range of <paramref name="query"/> or run into it, or null when the session is locked, also if it became locked
    /// during the read. <paramref name="start"/> makes an empty collection (again, if a transient database error repeats
    /// the read). Throws <see cref="TimeoutException"/> past the deadline or the statement timeout.
    /// </summary>
    /// <typeparam name="T">The collection to fill.</typeparam>
    public async Task<SampleRangeRead<T>?> ReadAsync<T>(
        Guid userId,
        Guid sessionId,
        SampleQuery query,
        Func<T> start,
        Action<T, DecryptedSample> add,
        CancellationToken cancellationToken)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(add);
        if (!vault.IsUnlocked(sessionId, userId))
        {
            return null;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(limits.Deadline);
        try
        {
            await using var outer = contexts.For(userId);
            return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                var collected = start();
                var progress = new SampleRangeProgress(limits, time);
                var open = await WalkAsync(userId, sessionId, query, sample => add(collected, sample), progress, deadline.Token);
                return open ? new SampleRangeRead<T>(collected, progress.Rows, progress.Stop, progress.OldestReadUs) : null;
            });
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested
            && (deadline.IsCancellationRequested || PostgresErrors.Is(exception, PostgresErrors.QueryCanceled)))
        {
            throw new TimeoutException("Reading the range took too long.", exception);
        }
    }

    // Those starting in the range first, then those that started before it and run into it. False when the keys are gone.
    private async Task<bool> WalkAsync(
        Guid userId,
        Guid sessionId,
        SampleQuery query,
        Action<DecryptedSample> add,
        SampleRangeProgress progress,
        CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await using var transaction = await BeginSnapshotAsync(context, cancellationToken);
        Task<bool> OpenChunk(List<SampleRow> rows) => OpenAsync(context, userId, sessionId, rows, add, cancellationToken);
        IQueryable<SampleRow> Inside(SampleQuery page) => SampleBrowser.Rows(context, userId, page, limits.ChunkRows);
        if (!await PagesAsync(query, Inside, OpenChunk, progress, cancellationToken))
        {
            return false;
        }

        if (progress.Stop != SampleRangeStop.None || query.FromUs == long.MinValue)
        {
            return true;
        }

        IQueryable<SampleRow> Running(SampleQuery page) => SampleBrowser.RunningRows(context, userId, query.FromUs, page, limits.ChunkRows);
        var earlier = query with { FromUs = long.MinValue, BeforeUs = query.FromUs };
        var open = await PagesAsync(earlier, Running, OpenChunk, progress, cancellationToken);
        if (progress.Stop != SampleRangeStop.None)
        {
            progress.CompleteFrom(query.FromUs);
        }

        return open;
    }

    private async Task<bool> PagesAsync(
        SampleQuery query,
        Func<SampleQuery, IQueryable<SampleRow>> read,
        Func<List<SampleRow>, Task<bool>> openChunk,
        SampleRangeProgress progress,
        CancellationToken cancellationToken)
    {
        var page = query;
        while (true)
        {
            var rows = await read(page).ToListAsync(cancellationToken);
            if (rows.Count > 0 && progress.OutOfTime)
            {
                progress.Stop = SampleRangeStop.Time;
                return true;
            }

            var taken = progress.Take(rows);
            if (!await openChunk(rows.GetRange(0, taken)))
            {
                return false;
            }

            if (taken < rows.Count || rows.Count < limits.ChunkRows)
            {
                return true;
            }

            // The upper bound lets the start index skip what earlier chunks read.
            var last = rows[^1];
            page = query with { BeforeUs = last.StartUs + 1, AfterUs = last.StartUs, AfterUuid = last.Uuid };
        }
    }

    private async Task<IAsyncDisposable> BeginSnapshotAsync(VitalStreamDbContext context, CancellationToken cancellationToken)
    {
        var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        await context.Database.ExecuteSqlAsync(
            $"SELECT set_config('statement_timeout', {(long)limits.StatementTimeout.TotalMilliseconds + "ms"}, true)", cancellationToken);
        return transaction;
    }

    private async Task<bool> OpenAsync(
        VitalStreamDbContext context,
        Guid userId,
        Guid sessionId,
        List<SampleRow> rows,
        Action<DecryptedSample> add,
        CancellationToken cancellationToken)
    {
        var keyIds = rows.Where(s => !s.TooLarge).Select(s => s.DataKeyId).Distinct().ToList();
        var dataKeys = await context.DataKeys.AsNoTracking()
            .Where(k => k.UserId == userId && keyIds.Contains(k.Id))
            .ToDictionaryAsync(k => k.Id, cancellationToken);

        // Only keys that are the account's current server keys open anything: none after a move to phone keys.
        var user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        var opened = vault.TryUse(
            sessionId,
            userId,
            keys =>
            {
                if (!keys.AreCurrentFor(user))
                {
                    return false;
                }

                using var decryption = new SampleDecryption(userId, keys, dataKeys);
                foreach (var row in rows)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    add(decryption.Read(row));
                }

                return true;
            },
            out var current);
        return opened && current;
    }
}
