// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Contracts.Api;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// Sample reads for the API. Every read runs in one read-only snapshot bound to the credential's account, under a
/// statement timeout (<see cref="ApiReadScope"/>), and is filtered to the groups its secret opens; payloads are
/// decrypted with the credential's own keys (<see cref="SampleOpener"/>). A page holds at most
/// <see cref="ApiReadLimits.MaxPageSize"/> rows and no more ciphertext than its charge pays for
/// (<see cref="SampleQueries.Fit"/>); oversized ciphertexts are left in the database. Pages go by an opaque cursor
/// (<see cref="ApiCursors"/>).
/// </summary>
public sealed class ApiSampleReader(BoundContextFactory contexts, ApiCursors cursors, TimeProvider time)
{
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

        return await ApiReadScope.RunAsync(contexts, access.Credential.UserId, async (context, token) =>
        {
            var rows = await SampleQueries.RangeAsync(context, group, range, (afterStart, afterSeq), limit + 1, token);
            var page = await SampleQueries.WithPayloadsAsync(context, SampleQueries.Fit(rows, limit), token);
            using var opener = await SampleOpener.LoadAsync(context, access, page, token);
            var next = page.Count < rows.Count ? cursors.SealSamples(access.Credential.Id, range, page[^1].StartUs, page[^1].ChangeSeq) : null;
            return new ApiSamplePage([.. page.Select(opener.Read)], next);
        }, cancellationToken);
    }

    /// <summary>One live sample of a readable group; null when there is none (also when it exists in another group or account).</summary>
    public async Task<ApiSample?> FindAsync(ApiReadAccess access, Guid uuid, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        var groups = access.Groups.ToList();
        return await ApiReadScope.RunAsync<ApiSample?>(contexts, access.Credential.UserId, async (context, token) =>
        {
            if (await SampleQueries.FindAsync(context, groups, uuid, token) is not { } row)
            {
                return null;
            }

            var page = await SampleQueries.WithPayloadsAsync(context, [row], token);
            using var opener = await SampleOpener.LoadAsync(context, access, page, token);
            return opener.Read(page[0]);
        }, cancellationToken);
    }

    /// <summary>
    /// Changes of readable groups after the cursor's position, oldest first. The page goes up to the account's newest
    /// change at the start of the read (<see cref="SampleQueries.NewestChangeAsync"/>); when nothing more is waiting,
    /// the next cursor moves to that change. Changes of one account become visible in sequence order, so none below
    /// that change can show up later.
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
        return await ApiReadScope.RunAsync(contexts, access.Credential.UserId, async (context, token) =>
        {
            var newest = await SampleQueries.NewestChangeAsync(context, token);
            var rows = await SampleQueries.ChangesAsync(context, groups, after, newest, limit + 1, token);
            var page = await SampleQueries.WithPayloadsAsync(context, SampleQueries.Fit(rows, limit), token);
            using var opener = await SampleOpener.LoadAsync(context, access, page, token);
            ApiChange[] changes = [.. page.Select(r => new ApiChange(r.Uuid, r.Type, TypeGroupNames.NameOf(r.Group), r.Deleted, r.Deleted ? null : opener.Read(r)))];
            var hasMore = page.Count < rows.Count;
            var next = hasMore
                ? cursors.SealChanges(access.Credential.Id, page[^1].ChangeSeq, caughtUpAt)
                : cursors.SealChanges(access.Credential.Id, Math.Max(after, newest), now);
            return new ApiChangeRead(new ApiChangePage(changes, next, hasMore), false);
        }, cancellationToken);
    }

    public override string ToString() => nameof(ApiSampleReader);
}
