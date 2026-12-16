// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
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
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (hook, secret) = await CreatedAsync(browser, "sleep");
        var bad = CredentialId(secret);
        var (other, _) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["activity"]));
        await using (var context = host.Contexts.For(userId))
        {
            await context.Database.ExecuteSqlAsync($"UPDATE api_credentials SET scopes = CAST({scopes} AS text[]) WHERE id = {bad}");
        }

        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(browser, other, "leaked")).StatusCode);
        Assert.True(await AccountSetupFlows.RotateGroupAsync(host, userId, browser, TypeGroup.Sleep));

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

    [PostgresTheory]
    [InlineData("created_at", "99999-01-01 00:00:00+00")]
    [InlineData("expires_at", "99999-01-01 00:00:00+00")]
    [InlineData("last_used_at", "99999-01-01 00:00:00+00")]
    [InlineData("muted_at", "99999-01-01 00:00:00+00")]
    [InlineData("created_at", "0044-03-15 00:00:00+00 BC")]
    [InlineData("known_networks", "{{a,b},{c,d}}")]
    [InlineData("scopes", "{{a,b},{c,d}}")]
    public async Task AColumnNobodyCanRead_StopsNoKeyChangeListOrExport(string column, string value)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (hook, secret) = await CreatedAsync(browser, "sleep");
        var (api, _) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["sleep"]));
        var (other, _) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["activity"]));
        Guid[] bad = [CredentialId(secret), api];
        await DamageAsync(host, userId, "api_credentials", column, value, bad);

        Assert.True(await AccountSetupFlows.RotateGroupAsync(host, userId, browser, TypeGroup.Sleep));
        await DamageAsync(host, userId, "api_credentials", column, value, bad);
        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(browser, other, "leaked")).StatusCode);
        Assert.Equal(2, await EpochAsync(host, userId, TypeGroup.Activity));
        Assert.DoesNotContain(await CredentialFlows.WrapsAsync(host, userId, bad[0]), w => w.GroupEpoch == 2);
        Assert.DoesNotContain(await CredentialFlows.WrapsAsync(host, userId, bad[1]), w => w.GroupEpoch == 2);

        await DamageAsync(host, userId, "api_credentials", column, value, bad);
        Assert.Equal("tampered", await StateAsync(browser, hook));
        var listed = (await CredentialFlows.ListedAsync(browser)).EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == api);
        Assert.True(listed.GetProperty("tampered").GetBoolean());
        await using (var context = host.Contexts.For(userId))
        {
            Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.CredentialKeyUnusable && n.CredentialId == bad[0]));
        }

        await DamageAsync(host, userId, "api_credentials", column, value, bad);
        (await browser.PostAsync("/account/export")).EnsureSuccessStatusCode();
        await DamageAsync(host, userId, "api_credentials", column, value, bad);
        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(browser, api, "leaked")).StatusCode);
        await DamageAsync(host, userId, "api_credentials", column, value, bad[..1]);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, hook, "leaked")).StatusCode);
    }

    [PostgresTheory]
    [InlineData("created_at")]
    [InlineData("next_attempt_at")]
    [InlineData("caught_up_at")]
    [InlineData("last_turn_at")]
    [InlineData("last_success_at")]
    [InlineData("idle_notified_at")]
    [InlineData("leased_until")]
    public async Task AHookRowNobodyCanRead_IsListedAsTampered_AndCanBeDeleted(string column)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (hook, _) = await CreatedAsync(browser, "sleep");
        var (fine, _) = await CreatedAsync(browser, "sleep");
        await DamageAsync(host, userId, "webhooks", column, "99999-01-01 00:00:00+00", [hook]);

        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync($"/account/webhooks/{hook}/rotate", new { })).StatusCode);
        await DamageAsync(host, userId, "webhooks", column, "99999-01-01 00:00:00+00", [hook]);
        Assert.Equal("tampered", await StateAsync(browser, hook));
        Assert.Equal("active", await StateAsync(browser, fine));
        await DamageAsync(host, userId, "webhooks", column, "99999-01-01 00:00:00+00", [hook]);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, hook)).StatusCode);
    }

    private static async Task DamageAsync(IdentityHost host, Guid userId, string table, string column, string value, Guid[] ids)
    {
        var type = value.StartsWith('{') ? "text[]" : "timestamptz";
        await using var context = host.Contexts.For(userId);
        var sql = "UPDATE " + table + " SET " + column + " = CAST({0} AS " + type + ") WHERE id = ANY({1})";
#pragma warning disable EF1002, EF1003 // The names are this test's own.
        var changed = await context.Database.ExecuteSqlRawAsync(sql, value, ids);
#pragma warning restore EF1002, EF1003
        Assert.Equal(ids.Length, changed);
    }

    private static async Task<int> EpochAsync(IdentityHost host, Guid userId, TypeGroup group)
    {
        await using var context = host.Contexts.For(userId);
        return await context.GroupKeys.Where(g => g.Group == group).MaxAsync(g => g.GroupEpoch);
    }
}
