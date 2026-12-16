// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>
/// As <see cref="GuardTableTests"/>, for what a phone-keyed account's API keys and management keys are given, and for
/// making new ones: a key revoked and put back, or with scopes nobody can parse, gets nothing, and while the anchor file is
/// lost nothing new is made.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneKeyGuardTableTests
{
    [PostgresTheory]
    [InlineData(GuardState.Healthy)]
    [InlineData(GuardState.Revoked)]
    [InlineData(GuardState.LostAnchor)]
    [InlineData(GuardState.BadScopes)]
    public async Task EveryOperation_InThisState(GuardState state)
    {
        await using var stage = await WebhookStage.StartAsync();
        var (reader, readerKey) = await CredentialFlows.CreatedAsync(stage.Browser, CredentialFlows.Body(read: ["activity"]));
        await stage.GrantAsync(reader, ["activity"], days: 30);
        var (manager, managerKey) = await KeyAsync(stage.Browser, ["activity"]);
        using var consumer = new SyntheticConsumer(stage.Host, readerKey);
        using var agent = new SyntheticConsumer(stage.Host, managerKey);
        await SpoilAsync(stage, state, reader);
        await SpoilAsync(stage, state, manager);
        var healthy = state == GuardState.Healthy;
        var mayCreate = state != GuardState.LostAnchor;

        var wrong = new List<string>();
        void Check(string operation, HttpStatusCode status, bool allowed)
        {
            if ((int)status is >= 200 and < 300 != allowed)
            {
                wrong.Add($"{operation}: answered {(int)status}");
            }
        }

        var hook = new { name = "Synthetic hook", url = WebhookFlows.Url, publicKey = ReceiverKey.PublicText, groups = new[] { "activity" } };
        Check("api-me", (await consumer.MeAsync()).StatusCode, healthy);
        Check("agent-keys", (await SendAsync(agent, HttpMethod.Get, ApiPath + "/keys")).Status, healthy);
        Check("agent-list", (await SendAsync(agent, HttpMethod.Get, ApiPath)).Status, healthy);
        Check("agent-create", (await SendAsync(agent, HttpMethod.Post, ApiPath, hook)).Status, healthy);
        Check("create-webhook", await CreateAsync(stage, "/account/webhooks", WebhookFlows.Body("activity")), mayCreate);
        Check("create-api-key", (await CredentialFlows.CreateAsync(stage.Browser, CredentialFlows.Body(read: ["activity"]))).StatusCode, mayCreate);
        Check("create-management-key", await CreateAsync(stage, "/account/management-keys", new { name = "Synthetic", manage = true, groups = new[] { "vitals" }, publicKey = ReceiverKey.PublicText }), mayCreate);

        Assert.True(wrong.Count == 0, state + "\n" + string.Join('\n', wrong));
    }

    private static async Task<HttpStatusCode> CreateAsync(WebhookStage stage, string path, object body)
    {
        using var response = await stage.Browser.PostAsync(path, body);
        return response.StatusCode;
    }

    private static async Task SpoilAsync(WebhookStage stage, GuardState state, Guid id)
    {
        switch (state)
        {
            case GuardState.Revoked:
                var copy = await RestoredRows.CopyAsync(stage.Host, stage.UserId, id);
                (await CredentialFlows.RevokeAsync(stage.Browser, id)).EnsureSuccessStatusCode();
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
