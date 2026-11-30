// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// An applied write counts as verified only once the phone's own sync shows it: a create when a sample with the UUID it
/// reported, of the same type, times and phone, uploaded after the write was queued, is stored; a delete when its target
/// is tombstoned by that phone. A verified create marks the sample as written by the credential, which is what lets the
/// same credential (and no other) ask to delete it later. Runs inside the caller's transaction, under the account lock.
/// </summary>
internal static class WriteVerification
{
    /// <summary>Matches applied, unverified creates of <paramref name="deviceId"/> with the samples it holds.</summary>
    public static async Task MatchCreatesAsync(VitalStreamDbContext context, Guid deviceId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var open = await context.WriteQueue
            .Where(w => w.DeviceId == deviceId && w.Operation == WriteOperation.Create && w.Status == WriteStatus.Applied
                        && w.VerifiedAt == null && w.AppliedSampleUuid != null)
            .ToListAsync(cancellationToken);
        foreach (var write in open)
        {
            var matched = await context.Samples
                .Where(s => s.Uuid == write.AppliedSampleUuid && s.UploadedByDevice == deviceId && s.Type == write.Type
                            && s.StartUs == write.StartUs && s.EndUs == write.EndUs && s.UploadedAt >= write.CreatedAt
                            && s.WriteCredentialId == null && s.DeletedAt == null)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.WriteCredentialId, write.CredentialId), cancellationToken);
            if (matched == 1)
            {
                write.VerifiedAt = now;
            }
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Marks applied deletes of <paramref name="deviceId"/> verified whose target that phone has tombstoned.</summary>
    public static async Task MatchDeletesAsync(VitalStreamDbContext context, Guid deviceId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var gone = context.Samples.Where(s => s.UploadedByDevice == deviceId && s.DeletedAt != null).Select(s => s.Uuid);
        await context.WriteQueue
            .Where(w => w.DeviceId == deviceId && w.Operation == WriteOperation.Delete && w.Status == WriteStatus.Applied
                        && w.VerifiedAt == null && gone.Contains(w.TargetSampleUuid!.Value))
            .ExecuteUpdateAsync(u => u.SetProperty(w => w.VerifiedAt, now), cancellationToken);
    }
}
