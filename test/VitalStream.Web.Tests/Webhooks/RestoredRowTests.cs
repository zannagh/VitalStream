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
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>A key change seals the new key to nobody the anchor outside the database calls revoked, whatever rows are put back.</summary>
[Trait("Db", "Postgres")]
public sealed class RestoredRowTests
{
    [PostgresFact]
    public async Task ARevokedApiKey_PutBackWithAPlantedWrap_GetsNoNewKey()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, _) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["sleep"]));
        var copy = await RestoredRows.CopyAsync(host, userId, id);
        Assert.Equal(HttpStatusCode.NoContent, (await CredentialFlows.RevokeAsync(browser, id, "leaked")).StatusCode);

        await copy.PutBackAsync(host, 2);
        await RotateAsync(host, userId, browser);

        Assert.DoesNotContain(3, await EpochsAsync(host, userId, id));
    }

    [PostgresFact]
    public async Task ADeletedWebhooksKey_PutBackWithAPlantedWrap_GetsNoNewKey()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, secret) = await CreatedAsync(browser, "sleep");
        var copy = await RestoredRows.CopyAsync(host, userId, CredentialId(secret));
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, id, "leaked")).StatusCode);

        await copy.PutBackAsync(host, 2);
        await RotateAsync(host, userId, browser);

        Assert.DoesNotContain(3, await EpochsAsync(host, userId, CredentialId(secret)));
    }

    [PostgresFact]
    public async Task WhileTheAnchorIsLost_NobodyGetsANewKey()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (_, secret) = await CreatedAsync(browser, "sleep");
        host.Factory.Services.GetRequiredService<ManifestAnchors>().MarkLost();

        await AccountSetupFlows.RotateGroupAsync(host, userId, browser, TypeGroup.Sleep);

        Assert.Equal([1], await EpochsAsync(host, userId, CredentialId(secret)));
    }

    [PostgresFact]
    public async Task AWrapPlantedForAnotherGroup_EarnsNothing_AndAMissingOneCostsNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (_, secret) = await CreatedAsync(browser, "sleep");
        var id = CredentialId(secret);
        await using (var context = host.Contexts.For(userId))
        {
            var held = await context.KeyWraps.AsNoTracking().SingleAsync(w => w.CredentialId == id);
            var planted = RestoredRows.Planted(held, 1);
            planted.Group = TypeGroup.Vitals;
            await context.KeyWraps.Where(w => w.CredentialId == id).ExecuteDeleteAsync();
            context.KeyWraps.Add(planted);
            await context.SaveChangesAsync();
        }

        await RotateAsync(host, userId, browser);
        Assert.True(await AccountSetupFlows.RotateGroupAsync(host, userId, browser, TypeGroup.Vitals));

        var wraps = await CredentialFlows.WrapsAsync(host, userId, id);
        Assert.Equal([2], wraps.Where(w => w.Group == TypeGroup.Sleep).Select(w => w.GroupEpoch!.Value));
        Assert.Equal([1], wraps.Where(w => w.Group == TypeGroup.Vitals).Select(w => w.GroupEpoch!.Value));
    }

    private static async Task RotateAsync(IdentityHost host, Guid userId, Browser browser) =>
        Assert.True(await AccountSetupFlows.RotateGroupAsync(host, userId, browser, TypeGroup.Sleep));

    private static async Task<List<int>> EpochsAsync(IdentityHost host, Guid userId, Guid id) =>
        [.. (await CredentialFlows.WrapsAsync(host, userId, id)).Select(w => w.GroupEpoch!.Value).Order()];
}
