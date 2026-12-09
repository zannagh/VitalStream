// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// What an upload to an account whose phone holds the keys must match (docs/phone-keys.md, "Sync under phone keys"). The
/// server's own manifest and group keys are gone there, so the newest phone manifest that the anchor vouches for decides:
/// the batch comes from the phone that manifest pins, at its key epoch, for a group it lists at that group's epoch. A
/// database writer can change neither: the anchor holds the manifest chain outside Postgres.
/// </summary>
internal static class PhoneKeyedUploads
{
    /// <summary>The refusal, or null; call under the account lock.</summary>
    public static async Task<UploadOutcome?> RefusalAsync(
        VitalStreamDbContext context, ManifestAnchors anchors, Guid userId, Guid deviceId, BatchUpload batch, CancellationToken cancellationToken)
    {
        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        if (!vouched || head is null)
        {
            return UploadOutcome.Unanchored;
        }

        var pin = head.Pin;
        if (pin.Phone.PhoneId != deviceId)
        {
            return UploadOutcome.NotAllowed;
        }

        return pin.KeyEpoch == batch.KeyEpoch && pin.Listed.Any(l => l.Group == batch.Group && l.GroupEpoch == batch.GroupEpoch)
            ? null
            : UploadOutcome.StaleKeys;
    }
}
