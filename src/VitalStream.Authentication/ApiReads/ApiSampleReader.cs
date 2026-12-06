// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Context;
using VitalStream.Authentication.Keys;
using VitalStream.Contracts.Api;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// Sample reads for the API. Every read runs in one read-only snapshot bound to the credential's account, under a
/// statement timeout (<see cref="ApiReadScope"/>), and is filtered to the groups wrapped for it; records leave
/// sealed, as stored (<see cref="SealedEnvelope"/>). A page holds at most
/// <see cref="ApiReadLimits.MaxPageSize"/> rows and no more ciphertext than its charge pays for
/// (<see cref="SampleQueries.Fit"/>); oversized ciphertexts are left in the database. Pages go by an opaque cursor
/// (<see cref="ApiCursors"/>). Context groups are read only while the account's switch is on (<see cref="ContextSwitch"/>),
/// asked inside the read's snapshot: a page or sample of one is refused otherwise, and the change feed then leaves out
/// their stored rows but keeps their deletions.
/// </summary>
public sealed class ApiSampleReader(BoundContextFactory contexts, ApiCursors cursors, ManifestAnchors anchors, TimeProvider time)
{
    /// <summary>A page of live samples of one type, by start time; null when the cursor is not one issued for this credential and range.</summary>
    public async Task<ApiContextRead<ApiSamplePage>?> PageAsync(ApiReadAccess access, TypeGroup group, SampleRange range, string? cursor, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(range);
        var (afterStart, afterSeq) = (long.MinValue, long.MinValue);
        if (cursor is not null && !cursors.TryOpenSamples(access.Reader, range, cursor, out afterStart, out afterSeq))
        {
            return null;
        }

        if (!access.CanRead(group))
        {
            throw new InvalidOperationException("The caller checks that the group is readable.");
        }

        var userId = access.Reader.UserId;
        return await ApiReadScope.RunAsync(contexts, userId, async (context, token) =>
        {
            if (ContextSwitch.IsContextGroup(group) && await ContextSwitch.ReadAsync(context, anchors, userId, token) != ContextSwitchState.On)
            {
                return new ApiContextRead<ApiSamplePage>(null, ContextOff: true);
            }

            var rows = await SampleQueries.RangeAsync(context, group, range, (afterStart, afterSeq), limit + 1, token);
            var page = await SampleQueries.WithPayloadsAsync(context, SampleQueries.Fit(rows, limit), token);
            var envelope = await SealedEnvelope.LoadAsync(context, access.Reader, page, token);
            var next = page.Count < rows.Count ? cursors.SealSamples(access.Reader, range, page[^1].StartUs, page[^1].ChangeSeq) : null;
            return new ApiContextRead<ApiSamplePage>(new ApiSamplePage(envelope.Keys, envelope.Records, next), ContextOff: false);
        }, cancellationToken);
    }

    /// <summary>One live sample of a readable group; null when there is none (also when it exists in another group or account).</summary>
    public async Task<ApiContextRead<ApiSealedSample>> FindAsync(ApiReadAccess access, Guid uuid, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        var (groups, userId) = (access.Groups.ToList(), access.Reader.UserId);
        return await ApiReadScope.RunAsync(contexts, userId, async (context, token) =>
        {
            if (await SampleQueries.FindAsync(context, groups, uuid, token) is not { } row)
            {
                return new ApiContextRead<ApiSealedSample>(null, ContextOff: false);
            }

            if (ContextSwitch.IsContextGroup(row.Group) && await ContextSwitch.ReadAsync(context, anchors, userId, token) != ContextSwitchState.On)
            {
                return new ApiContextRead<ApiSealedSample>(null, ContextOff: true);
            }

            var page = await SampleQueries.WithPayloadsAsync(context, [row], token);
            var envelope = await SealedEnvelope.LoadAsync(context, access.Reader, page, token);
            return new ApiContextRead<ApiSealedSample>(new ApiSealedSample(envelope.Keys, envelope.Records), ContextOff: false);
        }, cancellationToken);
    }

    /// <summary>
    /// Changes of readable groups after the cursor's position, oldest first. The page goes up to the account's newest
    /// change at the start of the read (<see cref="SampleQueries.NewestChangeAsync"/>); when nothing more is waiting,
    /// the next cursor moves to that change. Changes of one account become visible in sequence order, so none below
    /// that change can show up later. While the context switch is not on, stored rows of context groups are left out
    /// (their deletions still come); the cursor moves past them all the same, and nothing is marked: a range read gets them
    /// once the switch is on.
    /// </summary>
    public async Task<ApiChangeRead> ChangesAsync(ApiReadAccess access, string? cursor, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        var now = time.GetUtcNow().ToUnixTimeSeconds();
        var (after, caughtUpAt) = (0L, now);
        if (cursor is not null && !cursors.TryOpenChanges(access.Reader, cursor, out after, out caughtUpAt))
        {
            return new ApiChangeRead(null, false);
        }

        if (now - caughtUpAt > (long)ApiReadLimits.ChangeCursorLifetime.TotalSeconds)
        {
            return new ApiChangeRead(null, true);
        }

        var groups = access.Groups.ToList();
        return await ApiReadScope.RunAsync(contexts, access.Reader.UserId, async (context, token) =>
        {
            var newest = await SampleQueries.NewestChangeAsync(context, token);
            var on = !groups.Any(ContextSwitch.IsContextGroup) || await ContextSwitch.ReadAsync(context, anchors, access.Reader.UserId, token) == ContextSwitchState.On;
            var rows = await SampleQueries.ChangesAsync(context, groups, after, newest, limit + 1, g => !on && ContextSwitch.IsContextGroup(g) ? long.MaxValue : null, token);
            var page = await SampleQueries.WithPayloadsAsync(context, SampleQueries.Fit(rows, limit), token);
            var envelope = await SealedEnvelope.LoadAsync(context, access.Reader, page, token);
            var hasMore = page.Count < rows.Count;
            var next = hasMore
                ? cursors.SealChanges(access.Reader, page[^1].ChangeSeq, caughtUpAt)
                : cursors.SealChanges(access.Reader, Math.Max(after, newest), now);
            return new ApiChangeRead(new ApiChangePage(envelope.Keys, envelope.Records, next, hasMore), false);
        }, cancellationToken);
    }

    /// <summary>
    /// A changes cursor at the account's newest change now, without reading what came before: a sealed cache in a browser
    /// starts here, after reading its ranges whole, and later reads only what changed since.
    /// </summary>
    public async Task<string> ChangesStartAsync(ApiReadAccess access, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        var now = time.GetUtcNow().ToUnixTimeSeconds();
        var newest = await ApiReadScope.RunAsync(contexts, access.Reader.UserId, SampleQueries.NewestChangeAsync, cancellationToken);
        return cursors.SealChanges(access.Reader, newest, now);
    }

    public override string ToString() => nameof(ApiSampleReader);
}
