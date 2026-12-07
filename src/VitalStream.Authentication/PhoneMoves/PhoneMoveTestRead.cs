// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// What the phone opens before it moves: every group the server manifest lists and every epoch of it that holds stored
/// data (a row with its sealed payload), each with its newest such record. Only for the phone the keys were handed to,
/// while the account still holds server keys. The phone refuses the move unless one record of every epoch listed opens with
/// the handed-over keys, so no epoch's history seal goes unchecked. There is no cap: an account has few group epochs.
/// </summary>
public sealed class PhoneMoveTestRead(BoundContextFactory contexts, PendingPhoneMoves moves, IOptions<PhoneMoveOptions> options)
{
    /// <summary>The epochs and their records, or null when no move of this phone waits for them.</summary>
    public async Task<PhoneMoveTestAnswer?> ReadAsync(
        Guid userId,
        Guid deviceId,
        Guid moveId,
        CancellationToken cancellationToken)
    {
        if (!options.Value.Allows(userId) || moves.Find(userId, moveId) is not { } move || move.HandedOffTo != deviceId)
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
        var held = await context.Samples
            .Where(s => listed.Contains(s.Group) && s.DeletedAt == null && s.Nonce != null && s.Ciphertext != null)
            .Join(context.DataKeys, s => s.DataKeyId, k => k.Id, (s, k) => new { k.Group, k.GroupEpoch })
            .Where(k => listed.Contains(k.Group))
            .Distinct()
            .ToListAsync(cancellationToken);
        var epochs = held
            .Select(e => new PhoneMoveTestEpoch(TypeGroupNames.NameOf(e.Group), e.GroupEpoch))
            .OrderBy(e => e.Group, StringComparer.Ordinal)
            .ThenBy(e => e.GroupEpoch)
            .ToList();
        var records = new List<PhoneMoveTestRecord>();
        foreach (var epoch in epochs)
        {
            var group = TypeGroupNames.Parse(epoch.Group);
            if (await NewestAsync(context, group, epoch.GroupEpoch, cancellationToken) is { } record)
            {
                records.Add(record);
            }
        }

        return new PhoneMoveTestAnswer(epochs, records);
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
