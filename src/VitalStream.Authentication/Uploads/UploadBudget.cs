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
/// against the daily budgets. Both come from rows the database trigger on samples keeps, so no samples are counted here. A refused batch is not recorded, so the phone sends it again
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

    /// <summary>Null when <paramref name="fresh"/> fits; otherwise the refusal, with its notice added to the context.</summary>
    internal async Task<UploadResult?> CheckAsync(
        VitalStreamDbContext context,
        Guid userId,
        Guid deviceId,
        IReadOnlyList<SampleUpload> fresh,
        CancellationToken cancellationToken)
    {
        var (samples, bytes) = (fresh.Count, fresh.Sum(s => (long)s.Ciphertext.Length));
        var budget = await ExceededAsync(context, deviceId, samples, bytes, cancellationToken);
        if (budget is null)
        {
            return null;
        }

        var refusal = budget.StartsWith("AccountMax", StringComparison.Ordinal) ? UploadOutcome.StorageFull : UploadOutcome.OverDailyBudget;
        LogRefused(budget);
        await NoticeAsync(context, userId, deviceId, cancellationToken);
        return new UploadResult(refusal);
    }

    // The name of the first budget the batch would exceed, or null when it fits.
    private async Task<string?> ExceededAsync(VitalStreamDbContext context, Guid deviceId, long samples, long bytes, CancellationToken cancellationToken)
    {
        var limits = options.Value;
        var stored = await context.Users.Select(u => new { u.StoredSamples, u.StoredBytes }).SingleAsync(cancellationToken);
        var today = context.UploadDays.Where(d => d.Day == Today(time.GetUtcNow()));
        var (deviceSamples, deviceBytes) = await UsageAsync(today.Where(d => d.DeviceId == deviceId), cancellationToken);
        var (accountSamples, accountBytes) = await UsageAsync(today, cancellationToken);
        (string Name, bool Over)[] checks =
        [
            (nameof(UploadLimits.AccountMaxSamples), stored.StoredSamples + samples > limits.AccountMaxSamples),
            (nameof(UploadLimits.AccountMaxBytes), stored.StoredBytes + bytes > limits.AccountMaxBytes),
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
