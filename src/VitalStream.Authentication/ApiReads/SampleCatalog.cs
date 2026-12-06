// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Context;
using VitalStream.Authentication.Keys;
using VitalStream.Contracts.Api;
using VitalStream.Core.Data;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// Which sample types of the readable groups have live samples, and how far they reach. Only the readable groups'
/// types are asked about, one index lookup each for the earliest start and the latest end, so the cost does not grow
/// with the number of samples. The query is raw SQL, which the account filter does not cover: it names the account and
/// the groups itself. Context groups are listed only while the account's switch is on (<see cref="ContextSwitch"/>),
/// asked inside the read's snapshot: otherwise neither their types nor their sync status is answered.
/// </summary>
public sealed class SampleCatalog(BoundContextFactory contexts, ManifestAnchors anchors)
{
    public async Task<ApiTypeList> TypesAsync(ApiReadAccess access, CancellationToken cancellationToken)
    {
        var (_, rows) = await ReadAsync(access, cancellationToken);
        return new ApiTypeList([.. rows.OrderBy(r => r.Type, StringComparer.Ordinal).Select(r => new ApiTypeSpan(r.Type, Vs1TypeGroups.GroupByType[r.Type], r.EarliestStartUs, r.LatestEndUs, r.LatestStartUs))]);
    }

    public async Task<ApiSyncStatus> SyncStatusAsync(ApiReadAccess access, CancellationToken cancellationToken)
    {
        var (listed, rows) = await ReadAsync(access, cancellationToken);
        var groups = listed.Order(StringComparer.Ordinal).Select(group =>
        {
            var latest = rows.Where(r => Vs1TypeGroups.GroupByType[r.Type] == group).MaxBy(r => r.LatestEndUs);
            return new ApiGroupStatus(group, latest?.LatestEndUs, latest?.LatestUploadedAt);
        });
        return new ApiSyncStatus([.. groups]);
    }

    public override string ToString() => nameof(SampleCatalog);

    // The groups answered for now, and the spans of their types, from one snapshot.
    private async Task<(string[] Groups, List<TypeSpanRow> Rows)> ReadAsync(ApiReadAccess access, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        var userId = access.Reader.UserId;
        return await ApiReadScope.RunAsync(contexts, userId, async (context, token) =>
        {
            var on = !access.Groups.Any(ContextSwitch.IsContextGroup) || await ContextSwitch.ReadAsync(context, anchors, userId, token) == ContextSwitchState.On;
            var groups = access.Groups.Where(g => on || !ContextSwitch.IsContextGroup(g)).Select(TypeGroupNames.NameOf).ToArray();
            return (groups, await SpansAsync(context, userId, groups, token));
        }, cancellationToken);
    }

    private static async Task<List<TypeSpanRow>> SpansAsync(VitalStreamDbContext context, Guid userId, string[] groups, CancellationToken cancellationToken)
    {
        var types = Vs1TypeGroups.GroupByType.Where(t => groups.Contains(t.Value)).Select(t => t.Key).Order(StringComparer.Ordinal).ToArray();
        if (types.Length == 0)
        {
            return [];
        }

        return await context.Database.SqlQuery<TypeSpanRow>($"""
            SELECT t.type AS "Type", o.start_us AS "EarliestStartUs", n.end_us AS "LatestEndUs", n.uploaded_at AS "LatestUploadedAt",
                l.start_us AS "LatestStartUs"
            FROM unnest({types}) AS t(type)
            CROSS JOIN LATERAL (
                SELECT s.end_us, s.uploaded_at FROM samples s
                WHERE s.user_id = {userId} AND s.type = t.type AND s."group" = ANY({groups}) AND s.deleted_at IS NULL
                ORDER BY s.end_us DESC LIMIT 1) AS n
            CROSS JOIN LATERAL (
                SELECT s.start_us FROM samples s
                WHERE s.user_id = {userId} AND s.type = t.type AND s."group" = ANY({groups}) AND s.deleted_at IS NULL
                ORDER BY s.start_us LIMIT 1) AS o
            CROSS JOIN LATERAL (
                SELECT s.start_us FROM samples s
                WHERE s.user_id = {userId} AND s.type = t.type AND s."group" = ANY({groups}) AND s.deleted_at IS NULL
                ORDER BY s.start_us DESC LIMIT 1) AS l
            """).ToListAsync(cancellationToken);
    }
}
