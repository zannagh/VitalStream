// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// Checks a batch against the <see cref="UploadLimits"/>, inside the upload's transaction and under the account lock:
/// the account's stored totals (kept by a database trigger) against the hard cap, and what the device and the account
/// uploaded in the last 24 hours against the daily budgets. A refused batch is not recorded, so the phone sends it again
/// later; the owner gets one unread notice per device about it.
/// </summary>
public sealed class UploadBudget(IOptions<UploadLimits> options, TimeProvider time)
{
    /// <summary>Null when <paramref name="fresh"/> fits; otherwise the refusal, with its notice added to the context.</summary>
    internal async Task<UploadResult?> CheckAsync(
        VitalStreamDbContext context,
        Guid userId,
        Guid deviceId,
        IReadOnlyList<SampleUpload> fresh,
        CancellationToken cancellationToken)
    {
        var limits = options.Value;
        var (samples, bytes) = (fresh.Count, fresh.Sum(s => (long)s.Ciphertext.Length));
        var stored = await context.Users.Select(u => new { u.StoredSamples, u.StoredBytes }).SingleAsync(cancellationToken);
        UploadOutcome? refusal = null;
        if (stored.StoredSamples + samples > limits.AccountMaxSamples || stored.StoredBytes + bytes > limits.AccountMaxBytes)
        {
            refusal = UploadOutcome.StorageFull;
        }
        else
        {
            var since = time.GetUtcNow() - TimeSpan.FromDays(1);
            var recent = context.Samples.Where(s => s.UploadedAt >= since);
            var (deviceSamples, deviceBytes) = await UsageAsync(recent.Where(s => s.UploadedByDevice == deviceId), cancellationToken);
            var (accountSamples, accountBytes) = await UsageAsync(recent, cancellationToken);
            if (deviceSamples + samples > limits.DeviceDailySamples || deviceBytes + bytes > limits.DeviceDailyBytes
                || accountSamples + samples > limits.AccountDailySamples || accountBytes + bytes > limits.AccountDailyBytes)
            {
                refusal = UploadOutcome.OverDailyBudget;
            }
        }

        if (refusal is null)
        {
            return null;
        }

        await NoticeAsync(context, userId, deviceId, cancellationToken);
        return new UploadResult(refusal.Value);
    }

    private static async Task<(long Samples, long Bytes)> UsageAsync(IQueryable<Sample> samples, CancellationToken cancellationToken)
    {
        var usage = await samples.GroupBy(_ => 1)
            .Select(g => new { Samples = g.LongCount(), Bytes = g.Sum(s => (long?)s.Ciphertext!.Length) ?? 0 })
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
}
