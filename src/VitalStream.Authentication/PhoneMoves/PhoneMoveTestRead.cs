// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// The records the phone opens before it moves: for every group the server manifest lists and every epoch of it that
/// sealed data, the newest stored record of that epoch. Only for the phone the keys were handed to, while the account
/// still holds server keys. The phone stops the move if any of them does not open with the handed-over keys.
/// </summary>
public sealed class PhoneMoveTestRead(BoundContextFactory contexts, PendingPhoneMoves moves)
{
    /// <summary>At most this many records; an account has far fewer group epochs.</summary>
    public const int MaxRecords = 256;

    /// <summary>The records, or null when no move of this phone waits for them.</summary>
    public async Task<IReadOnlyList<PhoneMoveTestRecord>?> ReadAsync(
        Guid userId,
        Guid deviceId,
        Guid moveId,
        CancellationToken cancellationToken)
    {
        if (moves.Find(userId, moveId) is not { } move || move.HandedOffTo != deviceId)
        {
            return null;
        }

        await using var context = contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        if (user.KeyAuthority != KeyAuthority.Server || user.Manifest is null)
        {
            return null;
        }

        var listed = ManifestSigner.Decode(user.Manifest).Groups
            .Select(g => TypeGroupNames.TryParse(g.Group, out var group) ? group : (TypeGroup?)null)
            .OfType<TypeGroup>()
            .ToList();
        var epochs = await context.DataKeys
            .Where(k => listed.Contains(k.Group))
            .Select(k => new { k.Group, k.GroupEpoch })
            .Distinct()
            .Take(MaxRecords)
            .ToListAsync(cancellationToken);
        var records = new List<PhoneMoveTestRecord>();
        foreach (var epoch in epochs)
        {
            if (await NewestAsync(context, epoch.Group, epoch.GroupEpoch, cancellationToken) is { } record)
            {
                records.Add(record);
            }
        }

        return records;
    }

    private static Task<PhoneMoveTestRecord?> NewestAsync(
        VitalStreamDbContext context,
        TypeGroup typeGroup,
        int groupEpoch,
        CancellationToken cancellationToken)
    {
        var name = TypeGroupNames.NameOf(typeGroup);
        return context.Samples
            .Where(s => s.Group == typeGroup && s.DeletedAt == null && s.Nonce != null && s.Ciphertext != null)
            .Join(
                context.DataKeys.Where(k => k.Group == typeGroup && k.GroupEpoch == groupEpoch),
                s => s.DataKeyId,
                k => k.Id,
                (s, k) => new { Sample = s, Key = k })
            .OrderByDescending(r => r.Sample.UploadedAt)
            .Select(r => new PhoneMoveTestRecord(
                r.Sample.Uuid,
                r.Sample.Type,
                name,
                groupEpoch,
                r.Sample.StartUs,
                r.Sample.EndUs,
                r.Sample.SourceId,
                r.Sample.PayloadVersion,
                r.Sample.Nonce!,
                r.Sample.Ciphertext!,
                r.Key.HpkeEnc,
                r.Key.WrappedDek,
                r.Key.CommitTag))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
