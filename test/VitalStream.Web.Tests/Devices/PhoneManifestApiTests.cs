// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Sync;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;

namespace VitalStream.Web.Tests.Devices;

/// <summary><c>GET /sync/v1/phone-manifest</c>: the signed "no manifest" answer, for accounts that opted in to phone keys only.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneManifestApiTests
{
    private const string Path = "/sync/v1/phone-manifest";

    [PostgresFact]
    public async Task ServerAccount_GetsNotFound_AndItsManifestAnswerIsUnchanged()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);

        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync(ManifestRead)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.GetAsync(Path)).StatusCode);

        await ClearKeysAsync(host, userId);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync(ManifestRead)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);
    }

    [PostgresFact]
    public async Task PhoneAccount_WithServerKeys_GetsConflict()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        await SetAuthorityAsync(host, userId, KeyAuthority.Phone);

        Assert.Equal(HttpStatusCode.Conflict, (await phone.GetAsync(ManifestRead)).StatusCode);
    }

    [PostgresFact]
    public async Task PhoneAccount_WithoutManifestButAnchored_GetsServiceUnavailable_NeverTheStatement()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        await SetAuthorityAsync(host, userId, KeyAuthority.Phone);

        // A database put back to before the account's manifest: the anchor still holds it, and no reset is recorded.
        await ClearKeysAsync(host, userId);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await phone.GetAsync(ManifestRead)).StatusCode);
    }

    [PostgresFact]
    public async Task PhoneAccount_AfterAReset_GetsTheSignedStatement_BoundToItsAccountAndTime()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        await SetAuthorityAsync(host, userId, KeyAuthority.Phone);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        await anchors.StartCheck;
        var now = host.Clock.GetUtcNow();

        // As the reset worker does it: the keys are gone from the database before the anchor finishes the reset.
        await ClearKeysAsync(host, userId);
        anchors.IntendResetRequest(userId, now);
        anchors.ConfirmResetRequest(userId, now);
        anchors.BeginReset(userId);
        anchors.FinishReset(userId, now);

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

    private static async Task SetAuthorityAsync(IdentityHost host, Guid userId, KeyAuthority authority)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KeyAuthority, authority));
    }

    // What a carried-out reset leaves in the database: no identity key and no manifest.
    private static async Task ClearKeysAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u
            .SetProperty(x => x.IdentityPublicKey, (byte[]?)null)
            .SetProperty(x => x.Manifest, (byte[]?)null));
    }
}
