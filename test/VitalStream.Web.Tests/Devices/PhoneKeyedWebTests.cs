// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Ui;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The web while the phone holds the keys: what needs the passphrase or the server's keys says <c>phone_keys</c>; marking a
/// notice read needs a fresh passkey sign-in instead of an unlocked session, and so does confirming deletes over the cap;
/// the server's own manifest goes after 14 days.
/// </summary>
public sealed class PhoneKeyedWebTests
{
    [PostgresFact]
    public async Task ThePassphraseIsGone_StatusNeedsAFreshPasskey_AndTheOldManifestGoesAfter14Days()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);

        var notice = NoticeRows.New(moved.UserId, NoticeKind.PasskeyAdded, host.Clock.GetUtcNow());
        var noticeId = notice.Id;
        await using (var context = host.Contexts.For(moved.UserId))
        {
            context.Notices.Add(notice);
            await context.SaveChangesAsync();

            // The server's own manifest a moved account kept, as the move left it.
            var now = host.Clock.GetUtcNow();
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.SupersededManifest, new byte[] { 1 }).SetProperty(x => x.SupersededAt, now));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync($"/account/notices/{noticeId}/read")).StatusCode);
        host.Clock.Advance(RecoveryDevicePolicy.FreshSignIn + TimeSpan.FromSeconds(1));
        using var stale = await IdentityFlows.SignedInAsync(host, moved.UserId, SignInMethod.Apple);
        Assert.Equal(HttpStatusCode.Forbidden, (await stale.PostAsync($"/account/notices/{noticeId}/read")).StatusCode);

        var purge = host.Factory.Services.GetServices<IHostedService>().OfType<ExpiredRowPurge>().Single();
        host.Clock.Advance(ExpiredRowPurge.SupersededLifetime - TimeSpan.FromHours(1));
        await purge.PurgeOnceAsync(CancellationToken.None);
        await using (var context = host.Contexts.For(moved.UserId))
        {
            Assert.NotNull((await context.Users.SingleAsync()).SupersededManifest);
        }

        host.Clock.Advance(TimeSpan.FromHours(2));
        await purge.PurgeOnceAsync(CancellationToken.None);
        await using var after = host.Contexts.For(moved.UserId);
        var user = await after.Users.SingleAsync();
        Assert.Null(user.SupersededManifest);
        Assert.Null(user.SupersededAt);
    }

    [PostgresTheory]
    [InlineData("DELETE", "/account/devices/{device}")]
    public async Task WhatNeedsServerKeys_SaysPhoneKeys_EvenWithAFreshPasskey(string method, string route)
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        var path = route.Replace("{device}", moved.Phone.DeviceId.ToString(), StringComparison.Ordinal)
            .Replace("{hook}", moved.HookId.ToString(), StringComparison.Ordinal);

        await AssertPhoneKeysAsync(method == "DELETE"
            ? await browser.DeleteAsync(path)
            : await browser.PostAsync(path, new { since = host.Clock.GetUtcNow() }));
    }

    [PostgresTheory]
    [InlineData("/account/context/enable")]
    [InlineData("/account/context/disable")]
    [InlineData("/account/groups/vitals/rotate")]
    [InlineData("/account/devices/{device}/discard")]
    [InlineData("/account/export")]
    [InlineData("/account/webhooks/{hook}/rotate")]
    [InlineData("/account/webhooks/{hook}/resume")]
    public async Task WhatWentWithTheServerKeys_IsNotFound(string route)
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        var path = route.Replace("{device}", moved.Phone.DeviceId.ToString(), StringComparison.Ordinal)
            .Replace("{hook}", moved.HookId.ToString(), StringComparison.Ordinal);

        using var response = await browser.PostAsync(path, new { since = host.Clock.GetUtcNow() });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [PostgresFact]
    public async Task DeletesOverTheCap_AreConfirmedWithAFreshPasskey_OnThePhonesPage()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var uuids = Enumerable.Range(0, 25).Select(_ => Guid.NewGuid()).ToArray();
        var (batch, dataKey) = SealedToManifest(moved, uuids);
        using (dataKey)
        {
            await UploadTests.UploadAsync(moved.Phone, batch);
        }

        using (var deleted = await moved.Phone.SendAsync(HttpMethod.Post, "/sync/v1/deletes", body: new { uuids }))
        {
            Assert.Equal(5, (await deleted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("pending").GetInt32());
        }

        host.Clock.Advance(RecoveryDevicePolicy.FreshSignIn + TimeSpan.FromSeconds(1));
        var confirm = $"/account/devices/{moved.Phone.DeviceId}/pending-deletes/confirm";
        Assert.Equal(HttpStatusCode.Forbidden, (await moved.Browser.PostAsync(confirm)).StatusCode);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        Assert.Contains("Delete them", (await browser.OpenAsync("/devices")).Text, StringComparison.Ordinal);

        var done = await browser.SubmitAsync("/devices", "confirm-deletes", ("PendingDevice", moved.Phone.DeviceId.ToString()));

        Assert.Equal("/devices?done=deleted", done.Location);
        Assert.DoesNotContain("Delete them", (await browser.OpenAsync("/devices")).Text, StringComparison.Ordinal);
        await using var context = host.Contexts.For(moved.UserId);
        Assert.Equal(25, await context.Samples.CountAsync(s => s.DeletedAt != null));
        Assert.Equal(0, await context.PendingDeletes.CountAsync());
    }

    private static async Task AssertPhoneKeysAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("phone_keys", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());
        }
    }
}
