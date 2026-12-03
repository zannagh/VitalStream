// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Scopes nobody can parse take that one key out; every key change and revocation still works.</summary>
[Trait("Db", "Postgres")]
public sealed class MalformedRowTests
{
    [PostgresTheory]
    [InlineData("{NULL}")]
    [InlineData("{{hook:sleep,hook:sleep},{hook:sleep,hook:sleep}}")]
    public async Task OneBadRow_IsSkippedAndShown_AndStopsNothing(string scopes)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (hook, secret) = await CreatedAsync(browser, "sleep");
        var bad = CredentialId(secret);
        var (other, _) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["activity"]));
        await using (var context = host.Contexts.For(userId))
        {
            await context.Database.ExecuteSqlAsync($"UPDATE api_credentials SET scopes = CAST({scopes} AS text[]) WHERE id = {bad}");
        }

        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(browser, other, "leaked")).StatusCode);
        (await browser.PostAsync("/account/groups/sleep/rotate")).EnsureSuccessStatusCode();

        Assert.Equal(2, await EpochAsync(host, userId, TypeGroup.Activity));
        Assert.Equal(2, await EpochAsync(host, userId, TypeGroup.Sleep));
        Assert.DoesNotContain(await CredentialFlows.WrapsAsync(host, userId, bad), w => w.GroupEpoch == 2);
        Assert.Equal("tampered", await StateAsync(browser, hook));
        await using (var context = host.Contexts.For(userId))
        {
            Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.CredentialKeyUnusable && n.CredentialId == bad));
        }

        (await browser.GetAsync("/account/credentials")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, hook, "leaked")).StatusCode);
    }

    private static async Task<int> EpochAsync(IdentityHost host, Guid userId, TypeGroup group)
    {
        await using var context = host.Contexts.For(userId);
        return await context.GroupKeys.Where(g => g.Group == group).MaxAsync(g => g.GroupEpoch);
    }
}
