// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Payload;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// The queries of the API sample reads. Each one goes along an index to at most the rows it returns: range queries by
/// the start index and, for samples that started before the range, by the GiST index on their open span; the change
/// feed by (user, group, change) for each readable group. Payloads are loaded only for the rows a page keeps.
/// </summary>
internal static class SampleQueries
{
    private static readonly Expression<Func<Sample, ReadRow>> Columns = s => new ReadRow(
        s.Uuid,
        s.Type,
        s.Group,
        s.StartUs,
        s.EndUs,
        s.SourceId,
        s.PayloadVersion,
        s.DataKeyId,
        s.Ciphertext == null ? 0 : s.Ciphertext.Length,
        s.DeletedAt != null,
        s.ChangeSeq)
    {
        UploadedAt = s.UploadedAt,
    };

    /// <summary>
    /// Up to <paramref name="take"/> live samples of the range after the position, by start time. Those that started
    /// before the range and still run at its start come first, found by the span index (it matches the
    /// <c>ApiReadIndexes</c> migration); then those that start inside it, found by the start index.
    /// </summary>
    public static async Task<List<ReadRow>> RangeAsync(VitalStreamDbContext context, TypeGroup group, SampleRange range, (long Start, long Seq) after, int take, CancellationToken cancellationToken)
    {
        var rows = after.Start < range.FromUs ? await Running(context, group, range, after, take).ToListAsync(cancellationToken) : [];
        if (rows.Count < take)
        {
            rows.AddRange(await Starting(context, group, range, after, take - rows.Count).ToListAsync(cancellationToken));
        }

        return rows;
    }

    /// <summary>Live samples that started before the range and still run at its start, after the position; by the span index.</summary>
    public static IQueryable<ReadRow> Running(VitalStreamDbContext context, TypeGroup group, SampleRange range, (long Start, long Seq) after, int take)
    {
        var from = range.FromUs;
        return context.Samples.FromSql($"SELECT * FROM samples WHERE numrange(start_us::numeric, end_us::numeric, '()') @> {from}::numeric")
            .AsNoTracking().Where(Live(group, range.Type)).Where(s => s.StartUs < from).Where(Past(after))
            .OrderBy(s => s.StartUs).ThenBy(s => s.ChangeSeq).Take(take).Select(Columns);
    }

    /// <summary>Live samples that start inside the range, after the position; by the start index.</summary>
    public static IQueryable<ReadRow> Starting(VitalStreamDbContext context, TypeGroup group, SampleRange range, (long Start, long Seq) after, int take)
    {
        var (from, to) = (range.FromUs, range.ToUs);
        return context.Samples.AsNoTracking().Where(Live(group, range.Type)).Where(s => s.StartUs >= from && s.StartUs < to && s.EndUs > from).Where(Past(after))
            .OrderBy(s => s.StartUs).ThenBy(s => s.ChangeSeq).Take(take).Select(Columns);
    }

    /// <summary>One live sample of the given groups, or null.</summary>
    public static Task<ReadRow?> FindAsync(VitalStreamDbContext context, IReadOnlyCollection<TypeGroup> groups, Guid uuid, CancellationToken cancellationToken) =>
        context.Samples.AsNoTracking()
            .Where(s => s.Uuid == uuid && s.DeletedAt == null && groups.Contains(s.Group))
            .Select(Columns)
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The account's newest change visible now. It is bounded by what the change sequence has handed out, so a row
    /// whose number someone set beyond that in the database cannot move a cursor past changes still to come. Below
    /// that bound, the per-account lock of the change trigger makes every lower number of the account final.
    /// </summary>
    public static async Task<long> NewestChangeAsync(VitalStreamDbContext context, CancellationToken cancellationToken)
    {
        var issued = await context.Database
            .SqlQuery<long?>($"SELECT pg_sequence_last_value('public.samples_change_seq') AS \"Value\"")
            .SingleAsync(cancellationToken);
        if (issued is not { } bound)
        {
            return 0;
        }

        return await context.Samples.Where(s => s.ChangeSeq <= bound).MaxAsync(s => (long?)s.ChangeSeq, cancellationToken) ?? 0;
    }

    /// <summary>
    /// Up to <paramref name="take"/> changes in (after, newest] of the given groups, oldest first: one query per group, merged.
    /// Where <paramref name="storedAfter"/> gives a number for a group, its stored (not deleted) samples count only after it
    /// (<see cref="ChangeQueries"/>).
    /// </summary>
    public static async Task<List<ReadRow>> ChangesAsync(
        VitalStreamDbContext context,
        IReadOnlyCollection<TypeGroup> groups,
        long after,
        long newest,
        int take,
        Func<TypeGroup, long?>? storedAfter,
        CancellationToken cancellationToken)
    {
        var rows = new List<ReadRow>();
        foreach (var query in groups.SelectMany(group => ChangeQueries(context, group, after, newest, take, storedAfter?.Invoke(group))))
        {
            rows.AddRange(await query.ToListAsync(cancellationToken));
        }

        return [.. rows.OrderBy(r => r.ChangeSeq).Take(take)];
    }

    /// <summary>
    /// The queries for one group's changes, each along an index to at most <paramref name="take"/> rows. With a cut, the
    /// stored rows at or before it are never walked: every change after max(after, cut) by the group index, and the
    /// deletions up to the cut by the partial index of deleted rows.
    /// </summary>
    public static IEnumerable<IQueryable<ReadRow>> ChangeQueries(VitalStreamDbContext context, TypeGroup group, long after, long newest, int take, long? cut)
    {
        var from = Math.Max(after, cut ?? after);
        if (from < newest)
        {
            yield return context.Samples.AsNoTracking().Where(s => s.Group == group && s.ChangeSeq > from && s.ChangeSeq <= newest)
                .OrderBy(s => s.ChangeSeq).Take(take).Select(Columns);
        }

        var deletedThrough = Math.Min(cut ?? after, newest);
        if (deletedThrough > after)
        {
            yield return context.Samples.AsNoTracking().Where(s => s.Group == group && s.DeletedAt != null && s.ChangeSeq > after && s.ChangeSeq <= deletedThrough)
                .OrderBy(s => s.ChangeSeq).Take(take).Select(Columns);
        }
    }

    /// <summary>
    /// The longest prefix of the first <paramref name="limit"/> rows that <see cref="ApiReadLimits.PageCost"/> pays
    /// for, at one unit per started <see cref="ApiReadLimits.BytesPerRowUnit"/> of ciphertext. It always holds the
    /// first row, since a page is charged at least what the largest row costs.
    /// </summary>
    public static List<ReadRow> Fit(IReadOnlyList<ReadRow> rows, int limit)
    {
        var budget = ApiReadLimits.PageCost(limit);
        var page = new List<ReadRow>();
        foreach (var row in rows.Take(limit))
        {
            budget -= row.Units;
            if (budget < 0)
            {
                break;
            }

            page.Add(row);
        }

        return page;
    }

    /// <summary>
    /// Loads nonce and ciphertext for the live rows of <paramref name="page"/> that are not too large. A stored nonce
    /// of another size than VS1's is not loaded; such a row stays without payload and reads as unreadable.
    /// </summary>
    public static async Task<List<ReadRow>> WithPayloadsAsync(VitalStreamDbContext context, List<ReadRow> page, CancellationToken cancellationToken)
    {
        var ids = page.Where(r => !r.Deleted && !r.TooLarge && r.CiphertextBytes > 0).Select(r => r.Uuid).ToList();
        if (ids.Count == 0)
        {
            return page;
        }

        var payloads = await context.Samples.AsNoTracking()
            .Where(s => ids.Contains(s.Uuid) && s.DeletedAt == null
                && s.Nonce != null && s.Nonce.Length == SamplePayloadCipher.NonceSize
                && s.Ciphertext != null && s.Ciphertext.Length <= ApiReadLimits.MaxCiphertextBytes)
            .Select(s => new { s.Uuid, s.ChangeSeq, s.Nonce, s.Ciphertext })
            .ToDictionaryAsync(p => p.Uuid, cancellationToken);
        return [.. page.Select(r => payloads.TryGetValue(r.Uuid, out var p) && p.ChangeSeq == r.ChangeSeq ? r with { Nonce = p.Nonce, Ciphertext = p.Ciphertext } : r)];
    }

    private static Expression<Func<Sample, bool>> Live(TypeGroup group, string type) => s => s.Group == group && s.Type == type && s.DeletedAt == null;

    private static Expression<Func<Sample, bool>> Past((long Start, long Seq) after)
    {
        var (afterStart, afterSeq) = after;
        return s => s.StartUs > afterStart || (s.StartUs == afterStart && s.ChangeSeq > afterSeq);
    }
}
