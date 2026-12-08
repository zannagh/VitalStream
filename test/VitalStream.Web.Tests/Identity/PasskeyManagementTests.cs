// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Identity;

/// <summary>
/// The owner's passkeys: added and removed only after a fresh sign-in, never the last one, each change announced; a removed
/// passkey signs nobody in even with its row restored; an added passkey's ceremony never creates an account.
/// </summary>
public sealed class PasskeyManagementTests
{
    [PostgresFact]
    public async Task TheOwnerAddsAPasskey_AndRemovesTheOldOne_WhichThenSignsNobodyIn_EvenRestored()
    {
        await using var host = IdentityHost.Start();
        using var first = new SoftwareAuthenticator();
        using var second = new SoftwareAuthenticator();
        var userId = await PasskeyFlows.SeedAccountAsync(host, first);
        using var browser = host.NewBrowser();
        (await PasskeyFlows.LoginAsync(browser, first)).EnsureSuccessStatusCode();
        var firstId = Assert.Single(await ListAsync(browser));
        Assert.Equal(HttpStatusCode.Conflict, (await browser.DeleteAsync($"/account/passkeys/{firstId}")).StatusCode);

        // An added passkey's ceremony is of its own kind: it never makes an account.
        var misused = await browser.PostForJsonAsync("/account/passkeys/start");
        Assert.Single(misused.GetProperty("options").GetProperty("excludeCredentials").EnumerateArray());
        var stray = second.Create(misused.GetProperty("options"));
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/auth/register", PasskeyFlows.Finish(misused, stray))).StatusCode);

        var started = await browser.PostForJsonAsync("/account/passkeys/start");
        var credential = second.Create(started.GetProperty("options"));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/passkeys", PasskeyFlows.Finish(started, credential))).StatusCode);
        Assert.Equal(2, (await ListAsync(browser)).Count);

        Passkey removed;
        await using (var context = host.Contexts.For(userId))
        {
            removed = await context.Passkeys.AsNoTracking().SingleAsync(p => p.Id == firstId);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync($"/account/passkeys/{firstId}")).StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            var kinds = await context.Notices.Select(n => n.Kind).ToListAsync();
            Assert.Contains(NoticeKind.PasskeyAdded, kinds);
            Assert.Contains(NoticeKind.PasskeyRemoved, kinds);
            context.Passkeys.Add(removed);
            await context.SaveChangesAsync();
        }

        using var other = host.NewBrowser();
        using (var refused = await PasskeyFlows.LoginAsync(other, first))
        {
            Assert.False(refused.IsSuccessStatusCode);
        }

        second.UserHandle = userId.ToByteArray();
        (await PasskeyFlows.LoginAsync(other, second)).EnsureSuccessStatusCode();
        Assert.Single(await ListAsync(other));
    }

    [PostgresFact]
    public async Task AddingOrRemoving_NeedsAFreshSignIn()
    {
        await using var host = IdentityHost.Start();
        using var authenticator = new SoftwareAuthenticator();
        await PasskeyFlows.SeedAccountAsync(host, authenticator);
        using var browser = host.NewBrowser();
        (await PasskeyFlows.LoginAsync(browser, authenticator)).EnsureSuccessStatusCode();
        var id = Assert.Single(await ListAsync(browser));

        host.Clock.Advance(RecoveryDevicePolicy.FreshSignIn + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/passkeys/start")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.DeleteAsync($"/account/passkeys/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/account/passkeys")).StatusCode);
    }

    private static async Task<List<Guid>> ListAsync(Browser browser)
    {
        using var listed = await browser.GetAsync("/account/passkeys");
        listed.EnsureSuccessStatusCode();
        return [.. (await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Select(p => p.GetProperty("id").GetGuid())];
    }
}
