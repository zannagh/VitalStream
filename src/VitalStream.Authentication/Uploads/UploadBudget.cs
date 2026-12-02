// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// Checks a batch against the <see cref="UploadLimits"/>, inside the upload's transaction and under the account lock:
/// the account's stored totals against the hard cap, and what the device and the account uploaded on the current UTC day
/// against the daily budgets, which also count samples the account already held (<see cref="ChargeHeldAsync"/>). Both
/// come from rows the database trigger on samples keeps, so no samples are counted here. A refused batch is not recorded, so the phone sends it again
/// later; the owner gets one unread notice per device about it, and the log one event naming the budget (never counts,
/// types or identifiers).
/// </summary>
public sealed partial class UploadBudget(IOptions<UploadLimits> options, TimeProvider time, ILogger<UploadBudget> logger)
{
    public const string Category = "VitalStream.Authentication.Uploads.UploadBudget";

    /// <summary>The names the refusal event may carry, one per setting of <see cref="UploadLimits"/>.</summary>
    public static readonly IReadOnlySet<string> BudgetNames = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(UploadLimits.AccountMaxSamples), nameof(UploadLimits.AccountMaxBytes),
        nameof(UploadLimits.DeviceDailySamples), nameof(UploadLimits.DeviceDailyBytes),
        nameof(UploadLimits.AccountDailySamples), nameof(UploadLimits.AccountDailyBytes),
    };

    /// <summary>The UTC day the daily budgets count, as the trigger stamps it.</summary>
    public static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime);

    /// <summary>How long until the daily budgets start again, at the next UTC midnight.</summary>
    public static TimeSpan UntilTomorrow(DateTimeOffset now) => Today(now).AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) - now.UtcDateTime;

    /// <summary>
    /// Null when the batch fits: <paramref name="fresh"/> (the samples it would store) within the account's cap, and all
    /// of <paramref name="sent"/> (also those the account already holds) within the daily budgets. Otherwise the
    /// refusal, with its notice added to the context.
    /// </summary>
    internal async Task<UploadResult?> CheckAsync(
        VitalStreamDbContext context,
        Guid userId,
        Guid deviceId,
        IReadOnlyList<SampleUpload> sent,
        IReadOnlyList<SampleUpload> fresh,
        CancellationToken cancellationToken)
    {
        var budget = await ExceededAsync(context, deviceId, Size(sent), Size(fresh), cancellationToken);
        if (budget is null)
        {
            return null;
        }

        var refusal = budget.StartsWith("AccountMax", StringComparison.Ordinal) ? UploadOutcome.StorageFull : UploadOutcome.OverDailyBudget;
        LogRefused(budget);
        await NoticeAsync(context, userId, deviceId, cancellationToken);
        return new UploadResult(refusal);
    }

    /// <summary>
    /// Counts samples the account already held against today's budgets. The trigger counts only what is stored, and a
    /// phone sending held samples over and over still costs the server work and a batch row.
    /// </summary>
    internal async Task ChargeHeldAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, IReadOnlyList<SampleUpload> held, CancellationToken cancellationToken)
    {
        if (held.Count == 0)
        {
            return;
        }

        var (samples, bytes) = Size(held);
        var day = Today(time.GetUtcNow());
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO upload_days AS t (user_id, device_id, day, samples, bytes) VALUES ({userId}, {deviceId}, {day}, {samples}, {bytes})
            ON CONFLICT (user_id, device_id, day) DO UPDATE SET samples = t.samples + EXCLUDED.samples, bytes = t.bytes + EXCLUDED.bytes
            """,
            cancellationToken);
    }

    private static (long Samples, long Bytes) Size(IReadOnlyList<SampleUpload> samples) =>
        (samples.Count, samples.Sum(s => (long)s.Ciphertext.Length));

    // The name of the first budget the batch would exceed, or null when it fits.
    private async Task<string?> ExceededAsync(
        VitalStreamDbContext context, Guid deviceId, (long Samples, long Bytes) sent, (long Samples, long Bytes) fresh, CancellationToken cancellationToken)
    {
        var (samples, bytes) = sent;
        var limits = options.Value;
        var stored = await context.Users.Select(u => new { u.StoredSamples, u.StoredBytes }).SingleAsync(cancellationToken);
        var today = context.UploadDays.Where(d => d.Day == Today(time.GetUtcNow()));
        var (deviceSamples, deviceBytes) = await UsageAsync(today.Where(d => d.DeviceId == deviceId), cancellationToken);
        var (accountSamples, accountBytes) = await UsageAsync(today, cancellationToken);
        (string Name, bool Over)[] checks =
        [
            (nameof(UploadLimits.AccountMaxSamples), fresh.Samples > 0 && stored.StoredSamples + fresh.Samples > limits.AccountMaxSamples),
            (nameof(UploadLimits.AccountMaxBytes), fresh.Samples > 0 && stored.StoredBytes + fresh.Bytes > limits.AccountMaxBytes),
            (nameof(UploadLimits.DeviceDailySamples), deviceSamples + samples > limits.DeviceDailySamples),
            (nameof(UploadLimits.DeviceDailyBytes), deviceBytes + bytes > limits.DeviceDailyBytes),
            (nameof(UploadLimits.AccountDailySamples), accountSamples + samples > limits.AccountDailySamples),
            (nameof(UploadLimits.AccountDailyBytes), accountBytes + bytes > limits.AccountDailyBytes),
        ];
        return checks.FirstOrDefault(c => c.Over).Name;
    }

    private static async Task<(long Samples, long Bytes)> UsageAsync(IQueryable<UploadDay> days, CancellationToken cancellationToken)
    {
        var usage = await days.GroupBy(_ => 1)
            .Select(g => new { Samples = g.Sum(d => d.Samples), Bytes = g.Sum(d => d.Bytes) })
            .SingleOrDefaultAsync(cancellationToken);
        return usage is null ? (0, 0) : (usage.Samples, usage.Bytes);
    }

    private async Task NoticeAsync(VitalStreamDbContext context, Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        if (!await context.Notices.AnyAsync(n => n.Kind == NoticeKind.UploadLimitReached && n.DeviceId == deviceId && n.ReadAt == null, cancellationToken))
        {
            context.Notices.Add(NoticeRows.New(userId, NoticeKind.UploadLimitReached, time.GetUtcNow(), deviceId: deviceId));
            await context.SaveChangesAsync(cancellationToken);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "An upload batch was refused by the {Budget} budget")]
    private partial void LogRefused(string budget);
}
