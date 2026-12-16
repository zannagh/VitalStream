// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.ApiReads;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using static VitalStream.Web.Tests.Webhooks.ContextFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>A cut feed walks the rows it returns, not the stored context rows it leaves out.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedContextCutScaleTests
{
    private const int Stored = 50_000;

    [PostgresFact]
    public async Task ACutFeed_OverManyStoredContextRows_ReadsOnlyItsDeletions()
    {
        await using var stage = await ContextStageAsync();
        var seed = await stage.UploadAsync(1, "location", LocationType);
        var copies = $"""
            INSERT INTO samples (user_id, uuid, type, "group", start_us, end_us, source_id, payload_version, data_key_id, nonce,
                ciphertext, uploaded_by_device, write_credential_id, uploaded_at)
            SELECT user_id, gen_random_uuid(), type, "group", start_us + i, end_us + i, source_id, payload_version, data_key_id,
                nonce, ciphertext, uploaded_by_device, write_credential_id, uploaded_at
            FROM samples, generate_series(1, {Stored}) AS i WHERE uuid = '{seed[0]}';
            UPDATE samples SET deleted_at = now() WHERE uuid = '{seed[0]}';
            ANALYZE samples;
            """;
        await AsSuperuserAsync(stage.Host, copies);

        var (offRows, offRead) = await ReadAsync(stage, _ => long.MaxValue);
        var (onRows, onRead) = await ReadAsync(stage, _ => null);

        Assert.Equal([seed[0]], offRows.Select(r => r.Uuid));
        Assert.True(offRead < 100, $"read {offRead} rows");
        Assert.Equal(201, onRows.Count);
        Assert.True(onRead >= 200, $"read {onRead} rows");
    }

    // One cut feed of the location group, and how many sample rows Postgres read for it.
    private static async Task<(List<ReadRow> Rows, long Read)> ReadAsync(WebhookStage stage, Func<TypeGroup, long?> cut)
    {
        long newest;
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            newest = await SampleQueries.NewestChangeAsync(context, CancellationToken.None);
        }

        // In one read transaction, as the API reads: the counters then hold this transaction's reads only.
        return await ApiReadScope.RunAsync(stage.Host.Contexts, stage.UserId, async (context, token) =>
        {
            var rows = await SampleQueries.ChangesAsync(context, [TypeGroup.Location], 0, newest, 201, cut, token);
            var read = await context.Database.SqlQuery<long>($"""
                SELECT COALESCE(SUM(COALESCE(seq_tup_read, 0) + COALESCE(idx_tup_fetch, 0)), 0)::bigint AS "Value"
                FROM pg_stat_xact_user_tables WHERE relname = 'samples'
                """).SingleAsync(token);
            return (rows, read);
        }, CancellationToken.None);
    }
}
