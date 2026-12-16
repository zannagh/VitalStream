// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Steps of the context data tests: the owner's switch, and reading what a message carried.</summary>
internal static class ContextFlows
{
    public const string LocationType = "VitalStreamContextLocation";

    public const string WifiType = "VitalStreamContextWifi";

    /// <summary>A stage whose account has context data on, so location and device records can be stored and hooks made for them.</summary>
    public static async Task<WebhookStage> ContextStageAsync()
    {
        var stage = await WebhookStage.ServerKeyedAsync();
        await SwitchAsync(stage.Browser, on: true);
        return stage;
    }

    public static Task SwitchAsync(WebhookStage stage, bool on) => SwitchAsync(stage.Browser, on);

    public static async Task SwitchAsync(Browser browser, bool on)
    {
        using var response = await browser.PostAsync(on ? "/account/context/enable" : "/account/context/disable");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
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

    public static async Task<byte[]> ManifestAsync(WebhookStage stage)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        return (await context.Users.Select(u => u.Manifest).SingleAsync())!;
    }

    /// <summary>Puts a stored manifest, as a database writer or a restore would.</summary>
    public static async Task SetManifestAsync(WebhookStage stage, byte[] manifest)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, manifest));
    }

    /// <summary>Runs SQL as the database's superuser, as a database writer (or a test's trigger) would.</summary>
    public static async Task AsSuperuserAsync(IdentityHost host, string sql)
    {
        await using var connection = new NpgsqlConnection(host.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
