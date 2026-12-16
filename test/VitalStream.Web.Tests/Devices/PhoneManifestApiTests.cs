// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Sync;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;

namespace VitalStream.Web.Tests.Devices;

/// <summary><c>GET /sync/v1/phone-manifest</c>: the signed "no manifest" answer, for accounts that opted in to phone keys only.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneManifestApiTests
{
    private const string Path = "/sync/v1/phone-manifest";

    [PostgresFact]
    public async Task PhoneAccount_WithoutManifestButAnchored_GetsServiceUnavailable_NeverTheStatement()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone, _) = await PhoneSetupFlows.ReadyAsync(host);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync(ManifestRead)).StatusCode);

        // A database put back to before the account's manifest: the anchor still holds it, and no reset is recorded.
        await using (var context = host.Contexts.For(userId))
        {
            await context.PhoneManifests.ExecuteDeleteAsync();
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.PhonePin, (byte[]?)null));
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await phone.GetAsync(ManifestRead)).StatusCode);
    }

    [PostgresFact]
    public async Task PhoneAccount_BeforeItsFirstManifest_GetsTheSignedStatement_BoundToItsAccountAndTime()
    {
        await using var host = IdentityHost.Start();
        var (userId, phone) = await WithoutManifestAsync(host);
        var now = host.Clock.GetUtcNow();

        var challenge = RandomNumberGenerator.GetBytes(32);
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.GetAsync(Path)).StatusCode);
        var tooShort = $"{Path}?challenge={Base64Url.EncodeToString(challenge[..31])}";
        var padded = $"{Path}?challenge={Convert.ToBase64String(challenge)}";
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.GetAsync(tooShort)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.GetAsync(padded)).StatusCode);
        var response = await phone.GetAsync($"{Path}?challenge={Base64Url.EncodeToString(challenge)}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var view = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, view.GetProperty("manifest").ValueKind);
        var issuedAt = view.GetProperty("issuedAtMs").GetInt64();
        var signature = view.GetProperty("signature").GetBytesFromBase64();
        using var instance = InstanceKeys.Load(TestKeyFile.Path);
        Assert.Equal(now.ToUnixTimeMilliseconds(), issuedAt);
        Assert.Equal(instance.QueueSigningPublicKey, view.GetProperty("queueSigningKey").GetBytesFromBase64());
        Assert.True(NoManifestStatement.Verify(instance.QueueSigningPublicKey, userId, issuedAt, challenge, signature, now));
        var key = instance.QueueSigningPublicKey;
        Assert.False(NoManifestStatement.Verify(key, Guid.NewGuid(), issuedAt, challenge, signature, now));
        Assert.False(NoManifestStatement.Verify(instance.QueueSigningPublicKey, userId, issuedAt, new byte[32], signature, now));
    }
}
