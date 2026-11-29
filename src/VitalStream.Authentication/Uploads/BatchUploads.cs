// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// Stores upload batches without opening them: the data key and the samples go in as the phone sealed them. A batch is
/// one transaction, under the account lock (<see cref="AccountLock"/>), inside the execution strategy. The same
/// <c>(device, batch id)</c> with the same content hash returns the stored result, also when the first attempt committed
/// but its reply was lost; a different hash is refused. A sample UUID the account already holds (live or tombstoned) is
/// refused and listed, and the rest of the batch is stored. The change feed position is set by the database. The
/// stored manifest must be one the <see cref="ManifestAnchors"/> vouch for, and the batch's epochs those it lists.
/// </summary>
public sealed class BatchUploads(BoundContextFactory contexts, ManifestAnchors anchors, UploadBudget budget, TimeProvider time)
{
    /// <summary>Stores <paramref name="batch"/>, which must have passed <see cref="BatchRules.IsWellFormed"/>.</summary>
    public async Task<UploadResult> UploadAsync(Guid userId, Guid deviceId, BatchUpload batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var group = TypeGroupNames.Parse(batch.Group);
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var keyEpoch = await AccountLock.TakeAsync(context, userId, cancellationToken);
            var stored = await context.UploadBatches.AsNoTracking()
                .SingleOrDefaultAsync(b => b.DeviceId == deviceId && b.BatchId == batch.BatchId, cancellationToken);
            if (stored is not null)
            {
                return CryptographicOperations.FixedTimeEquals(stored.ContentHash, batch.ContentHash)
                    ? new UploadResult(UploadOutcome.Stored, Accepted(stored), stored.RejectedUuids)
                    : new UploadResult(UploadOutcome.HashMismatch);
            }

            if (!await context.Devices.AnyAsync(d => d.Id == deviceId && d.RevokedAt == null && !d.NeedsReconfirm, cancellationToken))
            {
                return UploadResult.NotAllowed;
            }

            var manifest = await context.Users.Select(u => u.Manifest).SingleAsync(cancellationToken);
            if ((manifest is null ? null : anchors.Check(userId, manifest)) is not { } anchor)
            {
                return new UploadResult(UploadOutcome.Unanchored);
            }

            var groupEpoch = await context.GroupKeys.Where(g => g.Group == group).MaxAsync(g => (int?)g.GroupEpoch, cancellationToken);
            if (keyEpoch != batch.KeyEpoch || groupEpoch != batch.GroupEpoch || !Matches(anchor, batch))
            {
                return new UploadResult(UploadOutcome.StaleKeys);
            }

            var result = await StoreAsync(context, userId, deviceId, group, batch, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }

    // The epochs must also be those of the newest manifest this server signed, which a database writer cannot change.
    private static bool Matches(ManifestAnchor anchor, BatchUpload batch) =>
        anchor.KeyEpoch == batch.KeyEpoch && anchor.GroupEpochs.TryGetValue(batch.Group, out var epoch) && epoch == batch.GroupEpoch;

    private static int Accepted(UploadBatch stored)
    {
        using var counts = JsonDocument.Parse(stored.ResultCounts);
        return counts.RootElement.GetProperty("accepted").GetInt32();
    }

    private async Task<UploadResult> StoreAsync(
        VitalStreamDbContext context,
        Guid userId,
        Guid deviceId,
        TypeGroup group,
        BatchUpload batch,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var uuids = batch.Samples.Select(s => s.Uuid).ToList();
        var taken = (await context.Samples.Where(s => uuids.Contains(s.Uuid)).Select(s => s.Uuid).ToListAsync(cancellationToken)).ToHashSet();
        var fresh = batch.Samples.Where(s => !taken.Contains(s.Uuid)).ToList();
        if (fresh.Count > 0 && await budget.CheckAsync(context, userId, deviceId, fresh, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (fresh.Count > 0)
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
            context.Samples.AddRange(fresh.Select(s => new Sample
            {
                UserId = userId, Uuid = s.Uuid, Type = s.Type, Group = group, StartUs = s.StartUs, EndUs = s.EndUs,
                SourceId = s.SourceId, PayloadVersion = s.PayloadVersion, DataKeyId = dataKey.Id, Nonce = s.Nonce,
                Ciphertext = s.Ciphertext, UploadedByDevice = deviceId, UploadedAt = now,
            }));
        }

        Guid[] rejected = [.. uuids.Where(taken.Contains)];
        context.UploadBatches.Add(new UploadBatch
        {
            DeviceId = deviceId,
            BatchId = batch.BatchId,
            UserId = userId,
            ContentHash = batch.ContentHash,
            ResultCounts = JsonSerializer.Serialize(new { accepted = fresh.Count, rejected = rejected.Length }),
            RejectedUuids = rejected,
            CreatedAt = now,
        });
        await context.SaveChangesAsync(cancellationToken);
        if (fresh.Count > 0)
        {
            await WriteVerification.MatchCreatesAsync(context, deviceId, now, cancellationToken);
        }

        return new UploadResult(UploadOutcome.Stored, fresh.Count, rejected);
    }
}
