// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.ApiReads;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Api;

/// <summary>
/// The range query's plans on a long history: samples that started before the range come from the GiST span index,
/// samples inside it from the start index, so neither walks older history. The rows are synthetic and written with
/// the triggers and foreign keys off, as only the planner looks at them.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ApiReadPlanTests
{
    private const string Type = "HKQuantityTypeIdentifierHeartRate";

    private const long Step = 60_000_000;

    // One short sample a minute for about a month, and one long one running through all of it.
    private static readonly string History = $"""
        SET session_replication_role = replica;
        INSERT INTO samples (user_id, uuid, type, "group", start_us, end_us, source_id, payload_version, data_key_id,
            nonce, ciphertext, uploaded_by_device, uploaded_at, change_seq)
        SELECT @user, gen_random_uuid(), '{Type}', 'vitals', g::bigint * {Step}, g::bigint * {Step} + 5000000, gen_random_uuid(), 1,
            gen_random_uuid(), '\x00', '\x00', gen_random_uuid(), now(), nextval('samples_change_seq')
        FROM generate_series(1, 50000) AS g;
        INSERT INTO samples (user_id, uuid, type, "group", start_us, end_us, source_id, payload_version, data_key_id,
            nonce, ciphertext, uploaded_by_device, uploaded_at, change_seq)
        VALUES (@user, gen_random_uuid(), '{Type}', 'vitals', 0, 60000::bigint * {Step}, gen_random_uuid(), 1,
            gen_random_uuid(), '\x00', '\x00', gen_random_uuid(), now(), nextval('samples_change_seq'));
        SET session_replication_role = origin;
        ANALYZE samples;
        """;

    [PostgresFact]
    public async Task RangeQuery_OnALongHistory_UsesTheSpanAndStartIndexes()
    {
        using var database = PostgresTestDatabase.Create();
        var userId = Guid.NewGuid();
        await using var context = database.CreateContext(userId);
        await context.Database.OpenConnectionAsync();
        await context.Database.ExecuteSqlRawAsync(History.Replace("@user", $"'{userId}'", StringComparison.Ordinal));
        var range = new SampleRange(Type, 40_000 * Step, (40_000 * Step) + (60 * Step));
        var start = (long.MinValue, long.MinValue);

        var running = await PlanAsync(SampleQueries.Running(context, TypeGroup.Vitals, range, start, 101));
        var starting = await PlanAsync(SampleQueries.Starting(context, TypeGroup.Vitals, range, start, 101));

        Assert.Contains("IX_samples_user_id_type_span", running, StringComparison.Ordinal);
        Assert.Contains("IX_samples_user_id_type_start_us", starting, StringComparison.Ordinal);
        Assert.DoesNotContain("Seq Scan", running + starting, StringComparison.Ordinal);
    }

    private static async Task<string> PlanAsync(IQueryable<ReadRow> query)
    {
        await using var command = query.CreateDbCommand();
        command.CommandText = "EXPLAIN " + command.CommandText;
        await using var reader = await command.ExecuteReaderAsync();
        var plan = new StringBuilder();
        while (await reader.ReadAsync())
        {
            plan.AppendLine(reader.GetString(0));
        }

        return plan.ToString();
    }
}
