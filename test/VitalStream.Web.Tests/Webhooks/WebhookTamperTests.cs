// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Someone who can only write the database cannot redirect, widen, revive or re-key a webhook.</summary>
[Trait("Db", "Postgres")]
public sealed class WebhookTamperTests
{
    [PostgresFact]
    public async Task AChangedAddressSigningKeyOrScope_StopsTheHook_AndItCannotGetANewSecret()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        Func<VitalStreamDbContext, Task<int>>[] changes =
        [
            c => c.Webhooks.ExecuteUpdateAsync(u => u.SetProperty(h => h.Url, "https://evil.example.test/")),
            c => c.Webhooks.ExecuteUpdateAsync(u => u.SetProperty(h => h.SealedSigningKey, new byte[72])),
            c => c.ApiCredentials.ExecuteUpdateAsync(u => u.SetProperty(x => x.Scopes, new[] { "hook:sleep", "hook:vitals" })),
            c => c.ApiCredentials.ExecuteUpdateAsync(u => u.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddYears(9))),
        ];
        foreach (var change in changes)
        {
            var (id, _) = await CreatedAsync(browser, "sleep");
            await using (var context = host.Contexts.For(userId))
            {
                await change(context);
            }

            Assert.False(await MayDeliverAsync(host, userId, id));
            Assert.Equal("tampered", await StateAsync(browser, id));
            Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync($"/account/webhooks/{id}/rotate", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, id)).StatusCode);
        }
    }

    [PostgresFact]
    public async Task ADeletedHooksRows_PutBackFromABackup_DeliverNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser, "sleep");
        var (webhook, credential) = await RowsAsync(host, userId, id);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(browser, id)).StatusCode);

        await using (var context = host.Contexts.For(userId))
        {
            await context.ApiCredentials.Where(c => c.Id == credential.Id).ExecuteUpdateAsync(u => u
                .SetProperty(c => c.RevokedAt, (DateTimeOffset?)null)
                .SetProperty(c => c.AccessWrapNonce, credential.AccessWrapNonce)
                .SetProperty(c => c.AccessWrapCiphertext, credential.AccessWrapCiphertext)
                .SetProperty(c => c.SealedAccessKey, credential.SealedAccessKey)
                .SetProperty(c => c.RowMac, credential.RowMac));
            context.Webhooks.Add(webhook);
            await context.SaveChangesAsync();
        }

        Assert.False(await MayDeliverAsync(host, userId, id));
        Assert.Equal("stopped", await StateAsync(browser, id));
    }

    [PostgresFact]
    public async Task PausingNeedsOnlyASignIn_ResumingNeedsTheStepUp()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(browser);
        host.Clock.Advance(TimeSpan.FromMinutes(11));

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync($"/account/webhooks/{id}/pause", new { })).StatusCode);
        Assert.Equal("paused", await StateAsync(browser, id));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync($"/account/webhooks/{id}/resume", new { })).StatusCode);
        Assert.Equal(WebhookState.Paused, (await RowsAsync(host, userId, id)).Webhook.State);
    }
}
