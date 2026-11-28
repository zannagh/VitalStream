// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Sync;
using VitalStream.Web.Sync;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

[Trait("Db", "Postgres")]
public sealed class SyncApiTests
{
    [PostgresFact]
    public async Task SyncApi_IgnoresSessionCookies_AndNeedsNoOrigin()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, phone) = await PairedAsync(host);
        Assert.NotNull(browser.Session);

        // A browser with a live, unlocked session but no device credential gets nowhere, from any origin.
        browser.Origin = "https://attacker.test";
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/sync/v1/notices")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.DeleteAsync("/sync/v1/device")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.DeleteAsync("/account/devices/" + phone.DeviceId)).StatusCode);

        // The phone sends no Origin at all.
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices")).StatusCode);
    }

    [PostgresFact]
    public async Task SyncApi_MatchesPathsIgnoringCase_AndRefusesBigOrUnauthenticatedBodiesBeforeReadingThem()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, phone) = await PairedAsync(host);
        browser.Origin = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/SYNC/v1/notices")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/Sync/V1/notices")).StatusCode);

        using var big = SyntheticPhone.Unenrolled(host);
        var oversized = new { code = new string('a', (int)SyncPaths.DefaultBodyLimit) };
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await big.EnrollAsync("unused", oversized)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.DeleteAsync("/sync/v1/reset")).StatusCode);
    }

    [PostgresFact]
    public async Task Manifest_ComesWithAFreshnessStatementOfTheQueueSigningKey()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        using var instance = InstanceKeys.Load(TestKeyFile.Path);

        var view = await (await phone.GetAsync("/sync/v1/manifest")).Content.ReadFromJsonAsync<JsonElement>();

        var manifest = view.GetProperty("manifest").GetBytesFromBase64();
        var issuedAt = view.GetProperty("issuedAtMs").GetInt64();
        var signature = view.GetProperty("freshnessSignature").GetBytesFromBase64();
        await using var context = host.Contexts.For(userId);
        Assert.Equal((await context.Users.SingleAsync()).Manifest, manifest);
        var now = host.Clock.GetUtcNow();
        Assert.True(SyncFreshness.Verify(instance.QueueSigningPublicKey, userId, manifest, issuedAt, signature, now, TimeSpan.FromMinutes(5)));
        Assert.False(SyncFreshness.Verify(instance.QueueSigningPublicKey, Guid.NewGuid(), manifest, issuedAt, signature, now, TimeSpan.FromMinutes(5)));
    }

    [PostgresFact]
    public async Task DeviceAfterAReset_ConfirmsOnceTheAccountHasKeysAgain()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, true));
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.IdentityPublicKey, (byte[]?)null));
        }

        Assert.Equal(HttpStatusCode.Conflict, (await phone.SendAsync(HttpMethod.Post, "/sync/v1/device/confirm")).StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.IdentityPublicKey, new byte[32]));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Post, "/sync/v1/device/confirm")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Post, "/sync/v1/device/confirm")).StatusCode);
        Assert.False((await DeviceAsync(host, userId, phone.DeviceId)).NeedsReconfirm);
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "DeviceConfirmed"));
    }
}
