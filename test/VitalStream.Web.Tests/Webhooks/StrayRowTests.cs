// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>A webhook row only a database writer makes: one with a state nobody knows. Every real state is left alone.</summary>
[Trait("Db", "Postgres")]
public sealed class StrayRowTests
{
    public static TheoryData<WebhookState> States => new(Enum.GetValues<WebhookState>());

    /// <summary>The list the damaged-row sweep keeps is the enum's: a state it missed would cost a healthy webhook its tag.</summary>
    [PostgresTheory]
    [MemberData(nameof(States))]
    public async Task ARealState_KeepsTheRowsTag(WebhookState state)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (hook, _) = await CreatedAsync(browser, "sleep");
        await StateOfAsync(host, userId, hook, state.ToString());

        Assert.Equal(state.ToString().ToLowerInvariant(), await StateAsync(browser, hook));
        Assert.NotNull((await RowsAsync(host, userId, hook)).Webhook.RowMac);
    }

    [PostgresTheory]
    [InlineData("Nonsense")]
    [InlineData("99")]
    [InlineData("")]
    public async Task AStateNobodyKnows_IsListedAsTampered_AndTheLeakedDeletionChangesEveryGroup(string state)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (hook, _) = await CreatedAsync(browser, "sleep");
        var (fine, _) = await CreatedAsync(browser, "sleep");
        await StateOfAsync(host, userId, hook, state);

        Assert.Equal("tampered", await StateAsync(browser, hook));
        Assert.Equal("active", await StateAsync(browser, fine));
        await StateOfAsync(host, userId, hook, state);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, hook, "leaked")).StatusCode);

        await using var context = host.Contexts.For(userId);
        var newest = await context.GroupKeys.GroupBy(g => g.Group).Select(g => g.Max(k => k.GroupEpoch)).ToListAsync();
        Assert.All(newest, epoch => Assert.Equal(2, epoch));
    }

    private static async Task StateOfAsync(IdentityHost host, Guid userId, Guid hook, string state)
    {
        await using var context = host.Contexts.For(userId);
        Assert.Equal(1, await context.Database.ExecuteSqlAsync($"UPDATE webhooks SET state = {state} WHERE id = {hook}"));
    }
}
