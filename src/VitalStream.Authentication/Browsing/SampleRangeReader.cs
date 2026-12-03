// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Data;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Browsing;

/// <summary>
/// Reads every sample of a range for its owner, newest first and a chunk at a time, in one read-only snapshot and within
/// <see cref="SampleRangeLimits"/>. Samples are opened as <see cref="SampleBrowser"/> opens them and handed to the
/// caller one by one; nothing of them is stored. Cancelling the token stops the read.
/// </summary>
public sealed class SampleRangeReader(BoundContextFactory contexts, KeyVault vault, SampleRangeLimits limits, TimeProvider time)
{
    /// <summary>
    /// Collects the samples of <paramref name="query"/>, or null when the session is locked, also if it became locked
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
                var progress = new SampleRangeProgress(limits);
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

    // False when the keys are gone.
    private async Task<bool> WalkAsync(
        Guid userId,
        Guid sessionId,
        SampleQuery query,
        Action<DecryptedSample> add,
        SampleRangeProgress progress,
        CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        await using var context = contexts.For(userId);
        await using var transaction = await BeginSnapshotAsync(context, cancellationToken);
        var page = query;
        while (true)
        {
            var rows = await SampleBrowser.Rows(context, userId, page, limits.ChunkRows).ToListAsync(cancellationToken);
            if (rows.Count > 0 && progress.Rows > 0 && time.GetElapsedTime(started) >= limits.ReadTime)
            {
                progress.Stop = SampleRangeStop.Time;
                return true;
            }

            var taken = progress.Take(rows);
            if (!await OpenAsync(context, userId, sessionId, rows.GetRange(0, taken), add, cancellationToken))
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
        return vault.TryUse(
            sessionId,
            userId,
            keys =>
            {
                using var decryption = new SampleDecryption(userId, keys, dataKeys);
                foreach (var row in rows)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    add(decryption.Read(row));
                }

                return true;
            },
            out _);
    }
}
