// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Context;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// Stores upload batches without opening them: the data key and the samples go in as the phone sealed them. A batch is
/// one transaction, under the account lock (<see cref="AccountLock"/>, waited for at most <see cref="LockWait"/>), inside
/// the execution strategy. The same <c>(device, batch id)</c> with the same content hash returns the stored result, also
/// when the first attempt committed but its reply was lost; a different hash is refused. A sample UUID the account
/// already holds (live or tombstoned) is refused and listed, and the rest of the batch is stored; refused samples count
/// against the daily budgets like stored ones, and their list is worked out again for a retry instead of being kept.
/// The change feed position is set by the database. Every account's phone holds its keys: the batch must match the newest
/// phone manifest the <see cref="ManifestAnchors"/> vouch for, from the phone it pins (<see cref="PhoneKeyedUploads"/>).
/// An account that does not read as phone-keyed (<see cref="PhoneKeyedAccount.Rule"/>) is refused as unanchored.
/// </summary>
public sealed class BatchUploads(BoundContextFactory contexts, ManifestAnchors anchors, UploadBudget budget, TimeProvider time)
{
    public static readonly TimeSpan LockWait = TimeSpan.FromSeconds(5);

    /// <summary>How long a batch's result is kept for retries; <see cref="DeletedSamplePurge"/> drops older ones.</summary>
    public static readonly TimeSpan ResultRetention = TimeSpan.FromDays(7);

    /// <summary>Stores <paramref name="batch"/>, which must have passed <see cref="BatchRules.IsWellFormed"/>.</summary>
    public Task<UploadResult> UploadAsync(Guid userId, Guid deviceId, BatchUpload batch, CancellationToken cancellationToken) =>
        UploadAsync(userId, deviceId, batch, cancellationToken, cancellationToken);

    /// <summary>
    /// As above; <paramref name="untilLocked"/> (the client's) cancels until the account lock is taken, and
    /// <paramref name="afterLocked"/> (the host's) after that, so a started transaction is not cut half way.
    /// </summary>
    public async Task<UploadResult> UploadAsync(
        Guid userId, Guid deviceId, BatchUpload batch, CancellationToken untilLocked, CancellationToken afterLocked)
    {
        ArgumentNullException.ThrowIfNull(batch);
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(untilLocked);
            try
            {
                await AccountLock.TakeWithinAsync(context, userId, LockWait, untilLocked);
            }
            catch (Exception exception) when (PostgresErrors.Is(exception, PostgresErrors.LockNotAvailable))
            {
                return new UploadResult(UploadOutcome.Busy);
            }

            var result = await UploadLockedAsync(context, userId, deviceId, batch, afterLocked);
            await transaction.CommitAsync(afterLocked);
            return result;
        });
    }

    private async Task<UploadResult> UploadLockedAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, BatchUpload batch, CancellationToken cancellationToken)
    {
        var stored = await context.UploadBatches.AsNoTracking()
            .SingleOrDefaultAsync(b => b.DeviceId == deviceId && b.BatchId == batch.BatchId, cancellationToken);
        if (stored is not null)
        {
            return CryptographicOperations.FixedTimeEquals(stored.ContentHash, batch.ContentHash)
                ? new UploadResult(UploadOutcome.Stored, Accepted(stored), await RejectedAgainAsync(context, deviceId, batch, cancellationToken), Resealed(stored))
                : new UploadResult(UploadOutcome.HashMismatch);
        }

        if (!await context.Devices.AnyAsync(d => d.Id == deviceId && d.RevokedAt == null && !d.NeedsReconfirm, cancellationToken))
        {
            return UploadResult.NotAllowed;
        }

        // Unvouched lets a context batch through here on purpose: PhoneKeyedUploads refuses it (503). Change both together.
        if (ContextData.IsContextGroup(batch.Group) && await ContextSwitch.ReadAsync(context, anchors, userId, cancellationToken) == ContextSwitchState.Off)
        {
            return new UploadResult(UploadOutcome.ContextOff);
        }

        // An account that does not read as phone-keyed (a server manifest still stored, say) takes nothing: there is no
        // other check to store it under.
        if (!await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return new UploadResult(UploadOutcome.Unanchored);
        }

        return await PhoneKeyedUploads.RefusalAsync(context, anchors, userId, deviceId, batch, cancellationToken) is { } refused
            ? new UploadResult(refused)
            : await StoreAsync(context, userId, deviceId, TypeGroupNames.Parse(batch.Group), batch, cancellationToken);
    }

    private static int Accepted(UploadBatch stored)
    {
        using var counts = JsonDocument.Parse(stored.ResultCounts);
        return counts.RootElement.GetProperty("accepted").GetInt32();
    }

    // Results stored before the re-sync have no count of resealed samples: there were none.
    private static int Resealed(UploadBatch stored)
    {
        using var counts = JsonDocument.Parse(stored.ResultCounts);
        return counts.RootElement.TryGetProperty("resealed", out var resealed) ? resealed.GetInt32() : 0;
    }

    // A retry carries the same samples (same hash) and data key; the samples stored under that key are the accepted ones.
    private static async Task<Guid[]> RejectedAgainAsync(
        VitalStreamDbContext context, Guid deviceId, BatchUpload batch, CancellationToken cancellationToken)
    {
        var uuids = batch.Samples.Select(s => s.Uuid).ToList();
        var keys = context.DataKeys.Where(k => k.HpkeEnc == batch.DataKey.HpkeEnc && k.WrappedDek == batch.DataKey.WrappedDek).Select(k => k.Id);
        var mine = (await context.Samples
            .Where(s => uuids.Contains(s.Uuid) && s.UploadedByDevice == deviceId && keys.Contains(s.DataKeyId))
            .Select(s => s.Uuid).ToListAsync(cancellationToken)).ToHashSet();
        return [.. uuids.Where(u => !mine.Contains(u))];
    }

    // A sample the account holds live under an older epoch of the group is not refused but sealed again: the history
    // re-sync (HistoryReseal).
    private async Task<UploadResult> StoreAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, TypeGroup group, BatchUpload batch, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var uuids = batch.Samples.Select(s => s.Uuid).ToList();
        var taken = (await context.Samples.Where(s => uuids.Contains(s.Uuid)).Select(s => s.Uuid).ToListAsync(cancellationToken)).ToHashSet();
        var older = await HistoryReseal.OlderAsync(context, group, batch.GroupEpoch, [.. batch.Samples], [.. taken], cancellationToken);
        var fresh = batch.Samples.Where(s => !taken.Contains(s.Uuid)).ToList();
        var resealed = batch.Samples.Where(s => older.Contains(s.Uuid)).ToList();
        if (await budget.CheckAsync(context, userId, deviceId, batch.Samples, fresh, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (fresh.Count > 0 || resealed.Count > 0)
        {
            var dataKey = AddDataKey(context, userId, group, batch);
            AddSamples(context, userId, deviceId, group, dataKey.Id, fresh, now);
            await HistoryReseal.SealAgainAsync(context, resealed, dataKey.Id, deviceId, now, cancellationToken);
        }

        taken.ExceptWith(older);
        Guid[] rejected = [.. uuids.Where(taken.Contains)];
        context.UploadBatches.Add(new UploadBatch
        {
            DeviceId = deviceId,
            BatchId = batch.BatchId,
            UserId = userId,
            ContentHash = batch.ContentHash,
            ResultCounts = JsonSerializer.Serialize(new { accepted = fresh.Count + resealed.Count, rejected = rejected.Length, resealed = resealed.Count }),
            CreatedAt = now,
        });
        await context.SaveChangesAsync(cancellationToken);

        // The batch that seals a group's last record from before the move again says so, once.
        if (resealed.Count > 0 && !await PhoneHistory.Older(context, group, batch.GroupEpoch).AnyAsync(cancellationToken))
        {
            context.Notices.Add(NoticeRows.New(userId, NoticeKind.HistoryResealed, now, group: group, deviceId: deviceId));
            await context.SaveChangesAsync(cancellationToken);
        }

        await budget.ChargeHeldAsync(context, userId, deviceId, batch.Samples.Where(s => taken.Contains(s.Uuid)).ToList(), cancellationToken);
        if (fresh.Count > 0)
        {
            await WriteVerification.MatchCreatesAsync(context, deviceId, now, cancellationToken);
        }

        return new UploadResult(UploadOutcome.Stored, fresh.Count + resealed.Count, rejected, resealed.Count);
    }

    private static DataKey AddDataKey(VitalStreamDbContext context, Guid userId, TypeGroup group, BatchUpload batch)
    {
        var dataKey = new DataKey
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Group = group,
            GroupEpoch = batch.GroupEpoch,
            HpkeEnc = batch.DataKey.HpkeEnc,
            WrappedDek = batch.DataKey.WrappedDek,
            CommitTag = batch.DataKey.CommitTag,
        };
        context.DataKeys.Add(dataKey);
        return dataKey;
    }

    private static void AddSamples(
        VitalStreamDbContext context, Guid userId, Guid deviceId, TypeGroup group, Guid dataKeyId, List<SampleUpload> fresh, DateTimeOffset now)
    {
        context.Samples.AddRange(fresh.Select(s => new Sample
        {
            UserId = userId, Uuid = s.Uuid, Type = s.Type, Group = group, StartUs = s.StartUs, EndUs = s.EndUs,
            SourceId = s.SourceId, PayloadVersion = s.PayloadVersion, DataKeyId = dataKeyId, Nonce = s.Nonce,
            Ciphertext = s.Ciphertext, UploadedByDevice = deviceId, UploadedAt = now,
        }));
    }
}
