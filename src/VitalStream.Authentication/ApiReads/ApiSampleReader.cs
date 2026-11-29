// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using VitalStream.Contracts.Api;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// Sample reads for the API. Every query runs in a context bound to the credential's account and is filtered to the
/// groups its secret opens; payloads are decrypted with the credential's own keys (<see cref="SampleOpener"/>). Only
/// the columns a reply needs are loaded, oversized ciphertexts are left in the database, and a page holds at most
/// <see cref="ApiReadLimits.MaxPageSize"/> rows. Pages go by an opaque cursor (<see cref="ApiCursors"/>).
/// </summary>
public sealed class ApiSampleReader(BoundContextFactory contexts, ApiCursors cursors, TimeProvider time)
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
        s.Nonce,
        s.DeletedAt == null && s.Ciphertext != null && s.Ciphertext.Length <= ApiReadLimits.MaxCiphertextBytes ? s.Ciphertext : null,
        s.Ciphertext != null && s.Ciphertext.Length > ApiReadLimits.MaxCiphertextBytes,
        s.DeletedAt != null,
        s.ChangeSeq);

    /// <summary>A page of live samples of one type, by start time; null when the cursor is not one issued for this credential and range.</summary>
    public async Task<ApiSamplePage?> PageAsync(ApiReadAccess access, TypeGroup group, SampleRange range, string? cursor, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(range);
        var (afterStart, afterSeq) = (long.MinValue, long.MinValue);
        if (cursor is not null && !cursors.TryOpenSamples(access.Credential.Id, range, cursor, out afterStart, out afterSeq))
        {
            return null;
        }

        if (!access.CanRead(group))
        {
            return new ApiSamplePage([], null);
        }

        // Samples longer than the span that started earlier are left out, so the query never walks all older history.
        var earliestStart = range.FromUs < long.MinValue + ApiReadLimits.MaxSampleSpanUs ? long.MinValue : range.FromUs - ApiReadLimits.MaxSampleSpanUs;

        await using var context = contexts.For(access.Credential.UserId);
        var rows = await context.Samples.AsNoTracking()
            .Where(s => s.Group == group && s.Type == range.Type && s.DeletedAt == null && s.StartUs < range.ToUs && s.EndUs > range.FromUs)
            .Where(s => s.StartUs > earliestStart)
            .Where(s => s.StartUs > afterStart || (s.StartUs == afterStart && s.ChangeSeq > afterSeq))
            .OrderBy(s => s.StartUs).ThenBy(s => s.ChangeSeq)
            .Take(limit + 1)
            .Select(Columns)
            .ToListAsync(cancellationToken);
        var page = rows.Take(limit).ToList();
        using var opener = await SampleOpener.LoadAsync(context, access, page, cancellationToken);
        var next = rows.Count > limit ? cursors.SealSamples(access.Credential.Id, range, page[^1].StartUs, page[^1].ChangeSeq) : null;
        return new ApiSamplePage([.. page.Select(opener.Read)], next);
    }

    /// <summary>One live sample of a readable group; null when there is none (also when it exists in another group or account).</summary>
    public async Task<ApiSample?> FindAsync(ApiReadAccess access, Guid uuid, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        var groups = access.Groups.ToList();
        await using var context = contexts.For(access.Credential.UserId);
        var row = await context.Samples.AsNoTracking()
            .Where(s => s.Uuid == uuid && s.DeletedAt == null && groups.Contains(s.Group))
            .Select(Columns)
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        using var opener = await SampleOpener.LoadAsync(context, access, [row], cancellationToken);
        return opener.Read(row);
    }

    /// <summary>
    /// Changes of readable groups after the cursor's position, oldest first. The page goes up to the account's newest
    /// change at the start of the read; when nothing more is waiting, the next cursor moves to that change, so rows of
    /// other groups are not scanned again on the next poll. Changes of one account become visible in sequence order,
    /// so none below that change can show up later.
    /// </summary>
    public async Task<ApiChangeRead> ChangesAsync(ApiReadAccess access, string? cursor, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        var now = time.GetUtcNow().ToUnixTimeSeconds();
        var (after, caughtUpAt) = (0L, now);
        if (cursor is not null && !cursors.TryOpenChanges(access.Credential.Id, cursor, out after, out caughtUpAt))
        {
            return new ApiChangeRead(null, false);
        }

        if (now - caughtUpAt > (long)ApiReadLimits.ChangeCursorLifetime.TotalSeconds)
        {
            return new ApiChangeRead(null, true);
        }

        var groups = access.Groups.ToList();
        await using var context = contexts.For(access.Credential.UserId);
        var newest = await context.Samples.MaxAsync(s => (long?)s.ChangeSeq, cancellationToken) ?? 0;
        var rows = await context.Samples.AsNoTracking()
            .Where(s => s.ChangeSeq > after && s.ChangeSeq <= newest && groups.Contains(s.Group))
            .OrderBy(s => s.ChangeSeq)
            .Take(limit + 1)
            .Select(Columns)
            .ToListAsync(cancellationToken);
        var page = rows.Take(limit).ToList();
        using var opener = await SampleOpener.LoadAsync(context, access, page, cancellationToken);
        var changes = page.Select(r => new ApiChange(r.Uuid, r.Type, TypeGroupNames.NameOf(r.Group), r.Deleted, r.Deleted ? null : opener.Read(r)));
        var hasMore = rows.Count > limit;
        var next = hasMore
            ? cursors.SealChanges(access.Credential.Id, page[^1].ChangeSeq, caughtUpAt)
            : cursors.SealChanges(access.Credential.Id, Math.Max(after, newest), now);
        return new ApiChangeRead(new ApiChangePage([.. changes], next, hasMore), false);
    }

    public override string ToString() => nameof(ApiSampleReader);
}
