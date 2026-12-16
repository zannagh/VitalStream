// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Sync;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The sync API's server manifest (<c>GET /sync/v1/manifest</c>) and the confirmation of a device after a reset, which
/// only an account whose server holds the keys has: they create server-keyed accounts and go with the server-keyed core.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedSyncApiTests
{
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
