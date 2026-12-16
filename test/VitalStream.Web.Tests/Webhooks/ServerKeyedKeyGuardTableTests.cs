// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Credentials;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Every bad state of a webhook on an account whose server holds the keys, for what API keys and management keys are given, and for making new ones.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedKeyGuardTableTests
{
    [PostgresTheory]
    [InlineData(GuardState.Healthy)]
    [InlineData(GuardState.PutBack)]
    [InlineData(GuardState.LostAnchor)]
    [InlineData(GuardState.BadScopes)]
    public async Task EveryOperation_InThisState(GuardState state)
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (reader, readerKey) = await CredentialFlows.CreatedAsync(stage.Browser, CredentialFlows.Body(read: ["activity"]));
        var (manager, managerKey) = await KeyAsync(stage.Browser, ["activity"]);
        using var consumer = new SyntheticConsumer(stage.Host, readerKey);
        using var agent = new SyntheticConsumer(stage.Host, managerKey);
        var body = await BodyAsync(agent, "activity");
        await SpoilAsync(stage, state, reader);
        await SpoilAsync(stage, state, manager);
        var healthy = state == GuardState.Healthy;
        var mayCreate = state != GuardState.LostAnchor;
        var before = await EpochsAsync(stage, reader, manager);

        var wrong = new List<string>();
        void Check(string operation, HttpStatusCode status, bool allowed)
        {
            if ((int)status is >= 200 and < 300 != allowed)
            {
                wrong.Add($"{operation}: answered {(int)status}");
            }
        }

        Check("api-me", (await consumer.MeAsync()).StatusCode, healthy);
        Check("agent-keys", (await SendAsync(agent, HttpMethod.Get, ApiPath + "/keys")).Status, healthy);
        Check("agent-list", (await SendAsync(agent, HttpMethod.Get, ApiPath)).Status, healthy);
        Check("agent-create", (await SendAsync(agent, HttpMethod.Post, ApiPath, body)).Status, healthy);
        Check("create-webhook", await CreateAsync(stage, "/account/webhooks", WebhookFlows.Body("activity")), mayCreate);
        Check("create-api-key", (await CredentialFlows.CreateAsync(stage.Browser)).StatusCode, mayCreate);
        Check("create-management-key", await CreateAsync(stage, "/account/management-keys", new { name = "Synthetic", manage = true, groups = new[] { "vitals" }, publicKey = ReceiverKey.PublicText }), mayCreate);
        var page = await (await stage.Browser.GetAsync("/api-access?replace=" + reader)).Content.ReadAsStringAsync();
        Check("replace", page.Contains("replace-title", StringComparison.Ordinal) ? HttpStatusCode.OK : HttpStatusCode.Conflict, healthy);
        await AccountSetupFlows.RotateGroupAsync(stage.Host, stage.UserId, stage.Browser, TypeGroup.Activity);
        Check("key-change", (await EpochsAsync(stage, reader, manager)).Except(before).Any() ? HttpStatusCode.OK : HttpStatusCode.Conflict, healthy);

        Assert.True(wrong.Count == 0, state + "\n" + string.Join('\n', wrong));
    }

    /// <summary>A webhook the key made may have been given more groups, and its rows may be hidden.</summary>
    [PostgresFact]
    public async Task ALeakedManagementKey_ChangesEveryGroup()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (manager, _) = await KeyAsync(stage.Browser, ["activity"]);

        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(stage.Browser, manager, "leaked")).StatusCode);

        await using var context = stage.Host.Contexts.For(stage.UserId);
        Assert.All(await context.GroupKeys.GroupBy(g => g.Group).Select(g => g.Max(k => k.GroupEpoch)).ToListAsync(), epoch => Assert.Equal(2, epoch));
    }

    private static async Task<HttpStatusCode> CreateAsync(WebhookStage stage, string path, object body)
    {
        using var response = await stage.Browser.PostAsync(path, body);
        return response.StatusCode;
    }

    private static async Task<List<(Guid Key, int Epoch)>> EpochsAsync(WebhookStage stage, params Guid[] keys)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var wraps = await context.KeyWraps.AsNoTracking().Where(w => w.CredentialId != null && keys.Contains(w.CredentialId.Value)).ToListAsync();
        return [.. wraps.Select(w => (w.CredentialId!.Value, w.GroupEpoch!.Value))];
    }

    private static async Task SpoilAsync(WebhookStage stage, GuardState state, Guid id)
    {
        switch (state)
        {
            case GuardState.PutBack:
                var copy = await RestoredRows.CopyAsync(stage.Host, stage.UserId, id);
                (await CredentialFlows.RevokeAsync(stage.Browser, id, "leaked")).EnsureSuccessStatusCode();
                await copy.PutBackAsync(stage.Host);
                break;
            case GuardState.LostAnchor:
                stage.Host.Factory.Services.GetRequiredService<ManifestAnchors>().MarkLost();
                break;
            case GuardState.BadScopes:
                await using (var context = stage.Host.Contexts.For(stage.UserId))
                {
                    Assert.Equal(1, await context.Database.ExecuteSqlAsync($"UPDATE api_credentials SET scopes = ARRAY[NULL]::text[] WHERE id = {id}"));
                }

                break;
        }
    }
}
