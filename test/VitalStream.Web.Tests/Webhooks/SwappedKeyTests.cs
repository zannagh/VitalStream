// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Deleting a webhook whose row a database writer pointed at a key that is not its own.</summary>
[Trait("Db", "Postgres")]
public sealed class SwappedKeyTests
{
    [PostgresTheory]
    [InlineData("routine")]
    [InlineData("leaked")]
    public async Task AnotherHooksKey_EndsThatHookOnlyAsLeaked(string reason)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (mine, _) = await CreatedAsync(browser, "sleep");
        var (other, live) = await FreedKeyAsync(host, userId, browser);
        await PointAsync(host, userId, mine, live);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, mine, reason)).StatusCode);

        var ends = reason == "leaked";
        Assert.Equal(ends, Anchors(host).IsWebhookDeleted(userId, other));
        Assert.Equal(ends, Anchors(host).IsCredentialRevoked(userId, live));
        if (!ends)
        {
            await PointAsync(host, userId, other, live);
            Assert.True(await MayDeliverAsync(host, userId, other));
        }
    }

    [PostgresTheory]
    [InlineData("routine")]
    [InlineData("leaked")]
    public async Task AnApiKey_EndsOnlyAsLeaked(string reason)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (mine, _) = await CreatedAsync(browser, "sleep");
        var (api, credential) = await CredentialFlows.CreatedAsync(browser);
        await PointAsync(host, userId, mine, api);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, mine, reason)).StatusCode);

        var expected = reason == "leaked" ? CredentialAuthOutcome.Refused : CredentialAuthOutcome.Accepted;
        Assert.Equal(expected, await CredentialFlows.AuthenticateAsync(host, credential));
    }

    [PostgresFact]
    public async Task AnApiKey_ShownByAHookWithNoKeyOfItsOwn_Ends_AndTheDeletionIsNoSuccess()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (mine, secret) = await CreatedAsync(browser, "sleep");
        var (api, credential) = await CredentialFlows.CreatedAsync(browser);
        await PointAsync(host, userId, mine, api);
        await HideKeyAsync(host, userId, CredentialId(secret));

        Assert.Equal(HttpStatusCode.Conflict, (await DeleteAsync(browser, mine)).StatusCode);

        Assert.Equal(CredentialAuthOutcome.Refused, await CredentialFlows.AuthenticateAsync(host, credential));
        await using var after = host.Contexts.For(userId);
        Assert.Equal(1, await after.Notices.CountAsync(n => n.Kind == NoticeKind.WebhookDeletionUnclear));
    }

    [PostgresFact]
    public async Task AKeyOfAHookThatIsGone_EndsWithIt()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (mine, _) = await CreatedAsync(browser, "sleep");
        var (other, live) = await FreedKeyAsync(host, userId, browser);
        await using (var context = host.Contexts.For(userId))
        {
            await context.WebhookDeliveries.Where(d => d.WebhookId == other).ExecuteDeleteAsync();
            Assert.Equal(1, await context.Webhooks.Where(h => h.Id == other).ExecuteDeleteAsync());
        }

        await PointAsync(host, userId, mine, live);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, mine)).StatusCode);
        Assert.True(Anchors(host).IsWebhookDeleted(userId, other) && Anchors(host).IsCredentialRevoked(userId, live));
    }

    [PostgresFact]
    public async Task WithNoKeyOfItsOwn_TheShownKeyEnds_AndTheDeletionIsNoSuccess()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (mine, secret) = await CreatedAsync(browser, "sleep");
        var own = CredentialId(secret);
        var (other, live) = await FreedKeyAsync(host, userId, browser);
        await PointAsync(host, userId, mine, live);
        await HideKeyAsync(host, userId, own);

        Assert.Equal(HttpStatusCode.Conflict, (await DeleteAsync(browser, mine)).StatusCode);

        Assert.True(Anchors(host).IsWebhookDeleted(userId, other) && Anchors(host).IsCredentialRevoked(userId, live));
        Assert.DoesNotContain((await ListedAsync(browser)).EnumerateArray(), h => h.GetProperty("id").GetGuid() == mine);
        await using var after = host.Contexts.For(userId);
        Assert.Equal(1, await after.Notices.CountAsync(n => n.Kind == NoticeKind.WebhookDeletionUnclear));
    }

    // Another webhook whose row points back at its former key, so that its live one is free to point another row at.
    private static async Task<(Guid Hook, Guid LiveKey)> FreedKeyAsync(IdentityHost host, Guid userId, Browser browser)
    {
        var (hook, _) = await CreatedAsync(browser, "activity");
        var former = (await RowsAsync(host, userId, hook)).Credential.Id;
        await RotatedAsync(browser, hook);
        var live = (await RowsAsync(host, userId, hook)).Credential.Id;
        await PointAsync(host, userId, hook, former);
        return (hook, live);
    }

    private static async Task HideKeyAsync(IdentityHost host, Guid userId, Guid credential)
    {
        await using var context = host.Contexts.For(userId);
        await context.Notices.Where(n => n.CredentialId == credential).ExecuteDeleteAsync();
        await context.KeyWraps.Where(w => w.CredentialId == credential).ExecuteDeleteAsync();
        Assert.Equal(1, await context.ApiCredentials.Where(c => c.Id == credential).ExecuteDeleteAsync());
    }

    private static ManifestAnchors Anchors(IdentityHost host) => host.Factory.Services.GetRequiredService<ManifestAnchors>();

    private static async Task PointAsync(IdentityHost host, Guid userId, Guid hook, Guid credential)
    {
        await using var context = host.Contexts.For(userId);
        Assert.Equal(1, await context.Webhooks.Where(h => h.Id == hook).ExecuteUpdateAsync(u => u.SetProperty(h => h.CredentialId, credential)));
    }
}
