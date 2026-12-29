// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using VitalStream.Authentication.Context;
using VitalStream.Core.Entities;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>
/// Steps of the context data tests on an account made by phone setup: the phone's switch (its manifest lists the context
/// groups or not), a database put back to an older phone head, and reading what a message carried.
/// </summary>
internal static class ContextFlows
{
    public const string LocationType = "VitalStreamContextLocation";

    public const string WifiType = "VitalStreamContextWifi";

    /// <summary>A stage whose phone has turned context data on, so location and device records can be stored and hooks made for them.</summary>
    public static async Task<WebhookStage> ContextStageAsync()
    {
        var stage = await WebhookStage.StartAsync();
        await stage.SetContextAsync(on: true);
        return stage;
    }

    public static Task SwitchAsync(WebhookStage stage, bool on) => stage.SetContextAsync(on);

    /// <summary>Deletes every stored location point and device event of the account.</summary>
    public static async Task DeleteStoredAsync(WebhookStage stage)
    {
        using var scope = stage.Host.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ContextData>().DeleteStoredAsync(stage.UserId, CancellationToken.None);
    }

    public static List<Guid> Uuids(WebhookStage stage, int index) =>
        [.. stage.Body(index).GetProperty("records").EnumerateArray().Select(r => r.GetProperty("uuid").GetGuid())];

    public static async Task<long> SkippedThroughAsync(WebhookStage stage, Guid webhookId)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        return await context.Webhooks.Where(h => h.Id == webhookId).Select(h => h.ContextSkippedThrough).SingleAsync();
    }

    public static async Task<long> ChangeOfAsync(WebhookStage stage, Guid uuid)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        return await context.Samples.Where(s => s.Uuid == uuid).Select(s => s.ChangeSeq).SingleAsync();
    }

    /// <summary>The account's phone head as stored now: its pin and every phone manifest row.</summary>
    public static async Task<(byte[] Pin, List<PhoneManifestRow> Rows)> HeadAsync(WebhookStage stage)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var pin = (await context.Users.Select(u => u.PhonePin).SingleAsync())!;
        return (pin, await context.PhoneManifests.AsNoTracking().OrderBy(r => r.Counter).ToListAsync());
    }

    /// <summary>
    /// Puts a head read before back, as a database writer or a restore would: the anchor outside Postgres vouches only for
    /// the newest head it saw, so an older one is vouched for by nobody until the newest is put back too.
    /// </summary>
    public static async Task SetHeadAsync(WebhookStage stage, (byte[] Pin, List<PhoneManifestRow> Rows) head)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var counters = head.Rows.Select(r => r.Counter).ToList();
        await context.PhoneManifests.Where(r => !counters.Contains(r.Counter)).ExecuteDeleteAsync();
        var kept = await context.PhoneManifests.Select(r => r.Counter).ToListAsync();
        context.PhoneManifests.AddRange(head.Rows.Where(r => !kept.Contains(r.Counter)).Select(Copy));
        await context.SaveChangesAsync();
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.PhonePin, head.Pin));
    }

    /// <summary>Runs SQL as the database's superuser, as a database writer (or a test's trigger) would.</summary>
    public static async Task AsSuperuserAsync(IdentityHost host, string sql)
    {
        await using var connection = new NpgsqlConnection(host.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 180 }; // Seeds 50,000 rows on busy machines.
        await command.ExecuteNonQueryAsync();
    }

    private static PhoneManifestRow Copy(PhoneManifestRow row) =>
        new() { UserId = row.UserId, Counter = row.Counter, Signed = row.Signed, Hash = row.Hash, ReceivedAt = row.ReceivedAt };
}
