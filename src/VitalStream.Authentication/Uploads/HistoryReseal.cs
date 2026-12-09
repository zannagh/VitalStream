// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// The history re-sync on an account whose phone holds the keys (docs/phone-keys.md, S3): the phone uploads its history
/// again under the group's current epoch, and a sample the account holds live under an older epoch of the same group is
/// sealed again in place (same id, new data key and ciphertext) instead of being refused as taken. The change feed moves
/// it, so readers fetch it again. A deleted sample stays refused.
/// </summary>
internal static class HistoryReseal
{
    /// <summary>
    /// The ids among <paramref name="taken"/> held live under an older epoch of <paramref name="group"/> with the same type,
    /// times and source as uploaded: only the same sample is sealed again, anything else stays refused as taken.
    /// </summary>
    public static async Task<HashSet<Guid>> OlderAsync(
        VitalStreamDbContext context, TypeGroup group, int groupEpoch, List<SampleUpload> uploads, List<Guid> taken, CancellationToken cancellationToken)
    {
        if (taken.Count == 0)
        {
            return [];
        }

        var olderKeys = context.DataKeys.Where(k => k.Group == group && k.GroupEpoch < groupEpoch).Select(k => k.Id);
        var rows = await context.Samples
            .Where(s => taken.Contains(s.Uuid) && s.DeletedAt == null && s.Group == group && olderKeys.Contains(s.DataKeyId))
            .Select(s => new { s.Uuid, s.Type, s.StartUs, s.EndUs, s.SourceId })
            .ToListAsync(cancellationToken);
        var uploaded = uploads.ToDictionary(u => u.Uuid);
        return [.. rows
            .Where(r => uploaded[r.Uuid] is var u && u.Type == r.Type && u.StartUs == r.StartUs && u.EndUs == r.EndUs && u.SourceId == r.SourceId)
            .Select(r => r.Uuid)];
    }

    /// <summary>Seals <paramref name="samples"/> again under <paramref name="dataKeyId"/>; saved with the batch.</summary>
    public static async Task SealAgainAsync(
        VitalStreamDbContext context, List<SampleUpload> samples, Guid dataKeyId, Guid deviceId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (samples.Count == 0)
        {
            return;
        }

        var ids = samples.Select(s => s.Uuid).ToList();
        var rows = await context.Samples.Where(s => ids.Contains(s.Uuid)).ToDictionaryAsync(s => s.Uuid, cancellationToken);
        foreach (var sample in samples)
        {
            var row = rows[sample.Uuid];

            // Type, times and source are the stored ones (OlderAsync); the data key change gives the row a new change number.
            row.PayloadVersion = sample.PayloadVersion;
            (row.DataKeyId, row.Nonce, row.Ciphertext, row.UploadedByDevice, row.UploadedAt) = (dataKeyId, sample.Nonce, sample.Ciphertext, deviceId, now);
        }
    }
}
