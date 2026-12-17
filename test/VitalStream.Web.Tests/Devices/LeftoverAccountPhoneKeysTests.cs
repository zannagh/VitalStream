// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// How the phone-key surfaces answer an account that does not read as phone-keyed: server authority in its row, or a
/// server manifest still in it. Each starts as an account made by phone setup, then has its row changed.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class LeftoverAccountPhoneKeysTests
{
    private const string Path = "/sync/v1/phone-manifest";

    [PostgresFact]
    public async Task ServerAuthority_GetsNotFound_AndTheServerManifestIsGoneForEveryAccount()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PhoneSetupFlows.PairedAsync(host);
        Assert.Equal(HttpStatusCode.Gone, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);

        await SetAuthorityAsync(host, userId, KeyAuthority.Server);

        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync(ManifestRead)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);
    }

    [PostgresFact]
    public async Task PhoneAccount_WithAServerManifestInItsRow_GetsConflict()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PhoneSetupFlows.PairedAsync(host);
        await WriteManifestAsync(host, userId);

        Assert.Equal(HttpStatusCode.Conflict, (await phone.GetAsync(ManifestRead)).StatusCode);
    }

    [PostgresFact]
    public async Task ServerAuthority_HasNoPhoneChain_NoPhoneHistory_AndNoRecoveryQr()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        await SetAuthorityAsync(host, userId, KeyAuthority.Server);

        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync($"{Path}/chain?after=0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync("/sync/v1/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsync(RecoveryFlows.QrPath)).StatusCode);
    }

    [PostgresFact]
    public async Task Intake_OnServerAuthority_GetsNotFound_AndWithAServerManifest_GetsHandover()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PhoneSetupFlows.PairedAsync(host);
        using var chain = new SyntheticPhoneChain(userId, phone.DeviceId);
        var genesis = chain.Genesis(host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 60_000);

        await SetAuthorityAsync(host, userId, KeyAuthority.Server);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(phone, genesis)).StatusCode);

        await SetAuthorityAsync(host, userId, KeyAuthority.Phone);
        await WriteManifestAsync(host, userId);
        using var handover = await PostAsync(phone, genesis);
        Assert.Equal(HttpStatusCode.Conflict, handover.StatusCode);
        Assert.Equal(PhoneIntakeResult.HandoverReason, (await handover.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());
    }

    [PostgresFact]
    public async Task RowReadsAsPhoneKeyed_ButTheAnchorHoldsAServerManifestAndNoReset_TakesNoGenesis()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        var (rootKey, made, _) = SyntheticKeys.Create(userId);
        rootKey.Dispose();
        Assert.NotNull(host.Factory.Services.GetRequiredService<ManifestAnchors>().Check(userId, made.Manifest!));
        await SetAuthorityAsync(host, userId, KeyAuthority.Phone);
        using var phone = await SyntheticPhone.SeededAsync(host, userId);
        using var chain = new SyntheticPhoneChain(userId, phone.DeviceId);

        using var refused = await PostAsync(phone, chain.Genesis(host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 60_000));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        await using var context = host.Contexts.For(userId);
        Assert.Equal(0, await context.PhoneManifests.CountAsync());
    }

    private static Task<HttpResponseMessage> PostAsync(SyntheticPhone phone, byte[] manifest) =>
        phone.SendAsync(HttpMethod.Post, Path, body: new { manifests = new[] { manifest } });

    private static async Task SetAuthorityAsync(IdentityHost host, Guid userId, KeyAuthority authority)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KeyAuthority, authority));
    }

    // Any bytes: the rule reads only whether the row holds a server manifest.
    private static async Task WriteManifestAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, RandomNumberGenerator.GetBytes(64)));
    }
}
