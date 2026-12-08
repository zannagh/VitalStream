// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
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

        // The session the first passkey signed in ends with it.
        using var secondBrowser = host.NewBrowser();
        second.UserHandle = userId.ToByteArray();
        (await PasskeyFlows.LoginAsync(secondBrowser, second)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await secondBrowser.DeleteAsync($"/account/passkeys/{firstId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/account/passkeys")).StatusCode);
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

        (await PasskeyFlows.LoginAsync(other, second)).EnsureSuccessStatusCode();
        Assert.Single(await ListAsync(other));
    }

    [PostgresFact]
    public async Task AddingOrRemoving_NeedsAFreshPasskeySignIn()
    {
        await using var host = IdentityHost.Start();
        using var authenticator = new SoftwareAuthenticator();
        var userId = await PasskeyFlows.SeedAccountAsync(host, authenticator);
        using (var notByPasskey = await IdentityFlows.SignedInAsync(host, userId))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await notByPasskey.PostAsync("/account/passkeys/start")).StatusCode);
        }

        using var browser = host.NewBrowser();
        (await PasskeyFlows.LoginAsync(browser, authenticator)).EnsureSuccessStatusCode();
        var id = Assert.Single(await ListAsync(browser));

        host.Clock.Advance(RecoveryDevicePolicy.FreshSignIn + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/passkeys/start")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.DeleteAsync($"/account/passkeys/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/account/passkeys")).StatusCode);
    }

    [PostgresFact]
    public async Task WhileThePhoneHoldsTheKeys_OnlyThePhoneRemovesPasskeys_AndEndsTheirSessions()
    {
        await using var host = IdentityHost.Start();
        var moved = await Devices.CredentialGrantFlows.MovedWithClientsAsync(host);
        using var mine = new SoftwareAuthenticator();
        using var stolen = new SoftwareAuthenticator();
        await PasskeyFlows.AddPasskeyAsync(host, moved.UserId, mine, tagged: true);
        await PasskeyFlows.AddPasskeyAsync(host, moved.UserId, stolen, tagged: true);
        using var thief = host.NewBrowser();
        (await PasskeyFlows.LoginAsync(thief, stolen)).EnsureSuccessStatusCode();
        var mineId = await IdOfAsync(host, moved.UserId, mine);
        var stolenId = await IdOfAsync(host, moved.UserId, stolen);
        using (var refused = await thief.DeleteAsync($"/account/passkeys/{mineId}"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("phone", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());
        }

        var recovery = await Devices.RecoveryFlows.AddRecoveryDeviceAsync(host, moved);
        Assert.Equal(HttpStatusCode.Forbidden, (await recovery.GetAsync("/sync/v1/passkeys")).StatusCode);
        using (var listed = await moved.Phone.GetAsync("/sync/v1/passkeys"))
        {
            var ids = (await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ToList();
            Assert.Contains(mineId, ids);
            Assert.Contains(stolenId, ids);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Delete, $"/sync/v1/passkeys/{stolenId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await thief.GetAsync("/account/passkeys")).StatusCode);
        await using var context = host.Contexts.For(moved.UserId);
        Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.PasskeyRemoved && n.DeviceId == moved.Phone.DeviceId));
        foreach (var id in (await context.Passkeys.Select(p => p.Id).ToListAsync()).Where(id => id != mineId))
        {
            Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Delete, $"/sync/v1/passkeys/{id}")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Conflict, (await moved.Phone.SendAsync(HttpMethod.Delete, $"/sync/v1/passkeys/{mineId}")).StatusCode);
    }

    [PostgresFact]
    public async Task OldRemovals_AreForgottenOnlyOnceTheirRowIsGone()
    {
        await using var host = IdentityHost.Start();
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        var userId = Guid.NewGuid();
        var gone = Guid.NewGuid();
        var kept = Guid.NewGuid();
        var now = host.Clock.GetUtcNow();
        var old = now - ManifestAnchors.PasskeyRemovalMemory - TimeSpan.FromDays(1);
        anchors.RemovePasskey(userId, gone, old, []);
        anchors.RemovePasskey(userId, kept, old, []);
        anchors.RemovePasskey(userId, Guid.NewGuid(), now, [kept]);
        Assert.False(anchors.IsPasskeyRemoved(userId, gone));
        Assert.True(anchors.IsPasskeyRemoved(userId, kept));
    }

    private static async Task<Guid> IdOfAsync(IdentityHost host, Guid userId, SoftwareAuthenticator authenticator)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Passkeys.Where(p => p.CredentialId == authenticator.CredentialId).Select(p => p.Id).SingleAsync();
    }

    private static async Task<List<Guid>> ListAsync(Browser browser)
    {
        using var listed = await browser.GetAsync("/account/passkeys");
        listed.EnsureSuccessStatusCode();
        return [.. (await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Select(p => p.GetProperty("id").GetGuid())];
    }
}
