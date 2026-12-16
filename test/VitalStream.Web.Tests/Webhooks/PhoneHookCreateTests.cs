// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>What a phone-keyed owner chooses when making a hook on the web, and what stopping one needs.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneHookCreateTests
{
    [PostgresFact]
    public async Task EveryGroupOfTheCatalogue_CanBeChosen()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await CredentialFlows.AccountAsync(host);
        var all = Enum.GetValues<TypeGroup>();

        var (id, _) = await CreatedAsync(browser, [.. all.Select(TypeGroupNames.NameOf)]);

        var (_, credential) = await RowsAsync(host, userId, id);
        Assert.Equal(all, CredentialScopes.HookGroups(credential.Scopes).Order());
    }

    [PostgresFact]
    public async Task AWebhook_DoesNotExpire_UnlessAskedTo()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (forever, _) = await stage.CreatedAsync("sleep");
        Assert.Equal(HttpStatusCode.BadRequest, (await stage.Browser.PostAsync("/account/webhooks", Limited(0))).StatusCode);
        using (var made = await stage.Browser.PostAsync("/account/webhooks", Limited(30)))
        {
            var (limited, secret) = await IssuedAsync(made);
            await stage.GrantAsync(CredentialId(secret), ["sleep"], days: 29);
            Assert.True(await MayDeliverAsync(stage.Host, stage.UserId, limited));

            stage.Host.Clock.Advance(TimeSpan.FromDays(31));

            Assert.True(await MayDeliverAsync(stage.Host, stage.UserId, forever));
            Assert.False(await MayDeliverAsync(stage.Host, stage.UserId, limited));
        }
    }

    [PostgresFact]
    public async Task AnAddressOnAnotherPort_IsRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await CredentialFlows.AccountAsync(host);

        var port = await browser.PostAsync("/account/webhooks", new { name = "port", url = "https://hooks.example.test:22/", publicKey = ReceiverKey.PublicText, groups = new[] { "activity" } });

        Assert.Equal(HttpStatusCode.BadRequest, port.StatusCode);
        await using var context = host.Contexts.For(userId);
        Assert.Empty(await context.Webhooks.ToListAsync());
    }

    [PostgresFact]
    public async Task PausingNeedsOnlyASignIn()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await stage.CreatedAsync("sleep");
        stage.Host.Clock.Advance(TimeSpan.FromMinutes(11));

        Assert.Equal(HttpStatusCode.NoContent, (await stage.Browser.PostAsync($"/account/webhooks/{id}/pause", new { })).StatusCode);

        Assert.Equal("paused", await StateAsync(stage.Browser, id));
        Assert.Equal(WebhookState.Paused, (await RowsAsync(stage.Host, stage.UserId, id)).Webhook.State);
    }

    private static object Limited(int days) => new { name = "limited", url = Url, publicKey = ReceiverKey.PublicText, groups = new[] { "sleep" }, expiresInDays = days };
}
