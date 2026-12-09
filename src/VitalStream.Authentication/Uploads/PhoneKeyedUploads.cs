// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// What an upload to an account whose phone holds the keys must match (docs/phone-keys.md, "Sync under phone keys"). The
/// server's own manifest and group keys are gone there, so the newest phone manifest that the anchor vouches for decides:
/// the batch comes from the phone that manifest pins, at its key epoch, for a group it lists at that group's epoch. A
/// database writer can change neither: the anchor holds the manifest chain outside Postgres. The group key row a data
/// key must name is added from that manifest's public key on the first upload at an epoch.
/// </summary>
internal static class PhoneKeyedUploads
{
    /// <summary>
    /// The refusal, or null; call under the account lock. An unvouched manifest is refused here (503), which is what
    /// lets <c>BatchUploads</c> pass a context batch whose switch reads unvouched.
    /// </summary>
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

        var listed = pin.Listed.FirstOrDefault(l => l.Group == batch.Group && l.GroupEpoch == batch.GroupEpoch);
        if (pin.KeyEpoch != batch.KeyEpoch || listed is null)
        {
            return UploadOutcome.StaleKeys;
        }

        return await MirrorGroupKeyAsync(context, userId, listed, cancellationToken);
    }

    // A data key names its group key row (the database's foreign key). Under phone keys the row only mirrors the public key
    // the vouched manifest lists, with no private half (as the move left the server's rows): added on the first upload at
    // that epoch, and a stored row that disagrees with the manifest takes nothing.
    private static async Task<UploadOutcome?> MirrorGroupKeyAsync(
        VitalStreamDbContext context, Guid userId, ManifestGroupKey listed, CancellationToken cancellationToken)
    {
        var group = TypeGroupNames.Parse(listed.Group);
        var epoch = (int)listed.GroupEpoch;
        var row = await context.GroupKeys.AsNoTracking().SingleOrDefaultAsync(g => g.Group == group && g.GroupEpoch == epoch, cancellationToken);
        if (row is null)
        {
            context.GroupKeys.Add(new GroupKey { UserId = userId, Group = group, GroupEpoch = epoch, PublicKey = listed.PublicKey, WrappedPrivateKey = [] });
            return null;
        }

        return row.PublicKey.AsSpan().SequenceEqual(listed.PublicKey) ? null : UploadOutcome.StaleKeys;
    }
}
