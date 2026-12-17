// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// An account whose anchor entry still holds the server manifest an earlier server anchored, with no reset since: its
/// phone takes no genesis, and no account is served a server manifest.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class AnchoredServerManifestTests
{
    [PostgresFact]
    public async Task ServerManifest_IsGoneForEveryAccount()
    {
        await using var host = IdentityHost.Start();
        var (_, _, phone) = await PhoneSetupFlows.PairedAsync(host);

        Assert.Equal(HttpStatusCode.Gone, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);
    }

    [PostgresFact]
    public async Task AnchorHoldingAServerManifestAndNoReset_TakesNoGenesis()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        AnchorFileEntries.RecordInHost(host, userId, entry => entry.Committed = AnchorFileEntries.ServerManifest(1));
        Assert.False(host.Factory.Services.GetRequiredService<ManifestAnchors>().HoldsNoManifest(userId));
        using var phone = await SyntheticPhone.SeededAsync(host, userId);
        using var chain = new SyntheticPhoneChain(userId, phone.DeviceId);

        using var refused = await phone.SendAsync(
            HttpMethod.Post,
            "/sync/v1/phone-manifest",
            body: new { manifests = new[] { chain.Genesis(host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 60_000) } });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        await using var context = host.Contexts.For(userId);
        Assert.Equal(0, await context.PhoneManifests.CountAsync());
    }
}
