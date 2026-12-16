// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Sync;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The sync API's server manifest (<c>GET /sync/v1/manifest</c>), which only an account whose server holds the keys has:
/// these tests create server-keyed accounts and go with the server-keyed core.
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
}
