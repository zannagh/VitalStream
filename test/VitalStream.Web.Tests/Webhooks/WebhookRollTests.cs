// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>The database cannot stretch an expiry or undo the owner's pause.</summary>
[Trait("Db", "Postgres")]
public sealed class WebhookRollTests
{
    [PostgresFact]
    public async Task AnEarlierCreationTimeInTheDatabase_DoesNotStretchTheExpiryOnARoll()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var made = await browser.PostAsync("/account/webhooks", new { name = "limited", url = Url, publicKey = ReceiverKey.PublicText, groups = new[] { "sleep" }, expiresInDays = 30 });
        made.EnsureSuccessStatusCode();
        var id = (await ListedAsync(browser))[0].GetProperty("id").GetGuid();
        await using (var context = host.Contexts.For(userId))
        {
            await context.ApiCredentials.ExecuteUpdateAsync(u => u.SetProperty(c => c.CreatedAt, host.Clock.Now.AddYears(-10)));
        }

        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync($"/account/webhooks/{id}/rotate", new { })).StatusCode);

        var (_, credential) = await RowsAsync(host, userId, id);
        Assert.InRange(credential.ExpiresAt, host.Clock.Now.AddDays(29), host.Clock.Now.AddDays(31));
    }

    [PostgresFact]
    public async Task AnOwnersPause_HoldsWhateverTheDatabaseSays_UntilTheOwnerResumes()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, "sleep");
        var before = (await RowsAsync(host, userId, id)).Webhook;
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync($"/account/webhooks/{id}/pause", new { })).StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Webhooks.ExecuteUpdateAsync(u => u.SetProperty(h => h.State, before.State).SetProperty(h => h.RowMac, before.RowMac));
        }

        Assert.Equal("paused", await StateAsync(browser, id));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync($"/account/webhooks/{id}/resume", new { })).StatusCode);
        Assert.Equal("active", await StateAsync(browser, id));
    }
}
