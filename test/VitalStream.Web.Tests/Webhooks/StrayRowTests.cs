// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Rows only a database writer makes: one pointed at another webhook's key, and one with a state nobody knows.</summary>
[Trait("Db", "Postgres")]
public sealed class StrayRowTests
{
    [PostgresTheory]
    [InlineData("routine")]
    [InlineData("leaked")]
    public async Task ADeletionThroughAnotherHooksKey_EndsThatHookOnlyAsLeaked(string reason)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (mine, _) = await CreatedAsync(browser, "sleep");
        var (other, _) = await CreatedAsync(browser, "activity");
        var (otherRow, otherKey) = await RowsAsync(host, userId, other);
        await RotatedAsync(browser, other);
        var (live, liveKey) = await RowsAsync(host, userId, other);
        await PointAsync(host, userId, other, otherKey.Id);
        await PointAsync(host, userId, mine, liveKey.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, mine, reason)).StatusCode);

        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        var ends = reason == "leaked";
        Assert.Equal(ends, anchors.IsWebhookDeleted(userId, other));
        Assert.Equal(ends, anchors.IsCredentialRevoked(userId, liveKey.Id));
        Assert.NotEqual(otherRow.CredentialId, live.CredentialId);
        if (!ends)
        {
            await PointAsync(host, userId, other, liveKey.Id);
            Assert.True(await MayDeliverAsync(host, userId, other));
        }
    }

    [PostgresTheory]
    [InlineData("Nonsense")]
    [InlineData("99")]
    [InlineData("")]
    public async Task AStateNobodyKnows_IsListedAsTampered_AndTheLeakedDeletionChangesEveryGroup(string state)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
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

    private static async Task PointAsync(IdentityHost host, Guid userId, Guid hook, Guid credential)
    {
        await using var context = host.Contexts.For(userId);
        Assert.Equal(1, await context.Webhooks.Where(h => h.Id == hook).ExecuteUpdateAsync(u => u.SetProperty(h => h.CredentialId, credential)));
    }

    private static async Task StateOfAsync(IdentityHost host, Guid userId, Guid hook, string state)
    {
        await using var context = host.Contexts.For(userId);
        Assert.Equal(1, await context.Database.ExecuteSqlAsync($"UPDATE webhooks SET state = {state} WHERE id = {hook}"));
    }
}
