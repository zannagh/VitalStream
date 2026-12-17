// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>
/// A phone-keyed hook whose rows a database writer changed: a changed address, signing key, scope, receiver key or expiry,
/// a state nobody knows, or a column nobody can read. Each stops only that hook, which is listed as tampered and can still
/// be deleted; every real state keeps its tag.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneHookRowTests
{
    public static TheoryData<WebhookState> States => new(Enum.GetValues<WebhookState>());

    [PostgresFact]
    public async Task AChangedAddressSigningKeyOrScope_StopsTheHook_AndItCanBeDeleted()
    {
        await using var stage = await WebhookStage.StartAsync();
        Func<VitalStreamDbContext, Guid, Task<int>>[] changes =
        [
            (c, id) => c.Webhooks.Where(h => h.Id == id).ExecuteUpdateAsync(u => u.SetProperty(h => h.Url, "https://evil.example.test/")),
            (c, id) => c.Webhooks.Where(h => h.Id == id).ExecuteUpdateAsync(u => u.SetProperty(h => h.SealedSigningKey, new byte[72])),
            (c, id) => c.ApiCredentials.Where(x => x.WebhookId == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Scopes, new[] { "hook:sleep", "hook:vitals" })),
            (c, id) => c.ApiCredentials.Where(x => x.WebhookId == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.PublicKey, Convert.FromBase64String(new ReceiverKey().Text))),
            (c, id) => c.ApiCredentials.Where(x => x.WebhookId == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddYears(9))),
        ];
        foreach (var change in changes)
        {
            var (id, _) = await stage.CreatedAsync("sleep");
            Assert.True(await MayDeliverAsync(stage.Host, stage.UserId, id));
            await using (var context = stage.Host.Contexts.For(stage.UserId))
            {
                Assert.Equal(1, await change(context, id));
            }

            Assert.False(await MayDeliverAsync(stage.Host, stage.UserId, id));
            Assert.Equal("tampered", await StateAsync(stage.Browser, id));
            Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(stage.Browser, id)).StatusCode);
        }
    }

    /// <summary>The list the damaged-row sweep keeps is the enum's: a state it missed would cost a healthy webhook its tag.</summary>
    [PostgresTheory]
    [MemberData(nameof(States))]
    public async Task ARealState_KeepsTheRowsTag(WebhookState state)
    {
        await using var stage = await WebhookStage.StartAsync();
        var (hook, _) = await stage.CreatedAsync("sleep");
        await SetAsync(stage, "state", state.ToString(), hook);

        Assert.Equal(state.ToString().ToLowerInvariant(), await StateAsync(stage.Browser, hook));
        Assert.NotNull((await RowsAsync(stage.Host, stage.UserId, hook)).Webhook.RowMac);
    }

    [PostgresFact]
    public async Task DeletingAHookAsLeaked_Answers204_AndRemovesIt()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (hook, _) = await stage.CreatedAsync("sleep");
        var (fine, _) = await stage.CreatedAsync("sleep");

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(stage.Browser, hook, "leaked")).StatusCode);

        var listed = (await ListedAsync(stage.Browser)).EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToList();
        Assert.DoesNotContain(hook, listed);
        Assert.Contains(fine, listed);
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(stage.Browser, hook)).StatusCode);
    }

    [PostgresTheory]
    [InlineData("state", "Nonsense")]
    [InlineData("state", "99")]
    [InlineData("state", "")]
    [InlineData("created_at", "99999-01-01 00:00:00+00")]
    [InlineData("next_attempt_at", "99999-01-01 00:00:00+00")]
    [InlineData("caught_up_at", "99999-01-01 00:00:00+00")]
    [InlineData("last_turn_at", "99999-01-01 00:00:00+00")]
    [InlineData("last_success_at", "99999-01-01 00:00:00+00")]
    [InlineData("idle_notified_at", "99999-01-01 00:00:00+00")]
    [InlineData("leased_until", "99999-01-01 00:00:00+00")]
    public async Task AHookRowNobodyCanRead_IsListedAsTampered_AndCanBeDeleted(string column, string value)
    {
        await using var stage = await WebhookStage.StartAsync();
        var (hook, _) = await stage.CreatedAsync("sleep");
        var (fine, _) = await stage.CreatedAsync("sleep");
        await SetAsync(stage, column, value, hook);

        Assert.Equal("tampered", await StateAsync(stage.Browser, hook));
        Assert.Equal("active", await StateAsync(stage.Browser, fine));
        await SetAsync(stage, column, value, hook);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(stage.Browser, hook)).StatusCode);
        Assert.Equal("active", await StateAsync(stage.Browser, fine));
    }

    [PostgresTheory]
    [InlineData("{NULL}")]
    [InlineData("{{hook:sleep,hook:sleep},{hook:sleep,hook:sleep}}")]
    public async Task ScopesNobodyCanParse_TakeOnlyThatHookOut(string scopes)
    {
        await using var stage = await WebhookStage.StartAsync();
        var (hook, secret) = await stage.CreatedAsync("sleep");
        var (fine, _) = await stage.CreatedAsync("sleep");
        var bad = CredentialId(secret);
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            Assert.Equal(1, await context.Database.ExecuteSqlAsync($"UPDATE api_credentials SET scopes = CAST({scopes} AS text[]) WHERE id = {bad}"));
        }

        Assert.Equal("tampered", await StateAsync(stage.Browser, hook));
        Assert.Equal("active", await StateAsync(stage.Browser, fine));
        Assert.True(await MayDeliverAsync(stage.Host, stage.UserId, fine));
        (await stage.Browser.GetAsync("/account/credentials")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(stage.Browser, hook)).StatusCode);
    }

    private static async Task SetAsync(WebhookStage stage, string column, string value, Guid hook)
    {
        var type = column == "state" ? "text" : "timestamptz";
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var sql = "UPDATE webhooks SET " + column + " = CAST({0} AS " + type + ") WHERE id = {1}";
#pragma warning disable EF1002, EF1003 // The names are this test's own.
        Assert.Equal(1, await context.Database.ExecuteSqlRawAsync(sql, value, hook));
#pragma warning restore EF1002, EF1003
    }
}
