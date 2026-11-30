// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Valid secrets and rows of the writer's own account are worthless when moved onto someone else's row: a device secret
/// hash copied to another phone, a credential renamed in the database, and an instance whose manifests were blanked.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class SpliceTests
{
    [PostgresFact]
    public async Task DeviceSecretHashCopiedToAnotherPhonesRow_DoesNotSignInAsThatPhone()
    {
        await using var host = IdentityHost.Start();
        var (victimId, _, victim) = await PairedAsync(host);
        var (attackerId, _, attacker) = await PairedAsync(host);
        byte[] own;
        await using (var context = host.Contexts.For(attackerId))
        {
            own = await context.Devices.Where(d => d.Id == attacker.DeviceId).Select(d => d.TokenHash).SingleAsync();
        }

        // The writer moves its own phone's stored secret onto the victim's phone row (the value must stay unique).
        await using (var context = host.Contexts.For(attackerId))
        {
            await context.Devices.Where(d => d.Id == attacker.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.TokenHash, new byte[32]));
        }

        await using (var context = host.Contexts.For(victimId))
        {
            await context.Devices.Where(d => d.Id == victim.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.TokenHash, own));
        }

        using var spliced = await attacker.SendAsync(HttpMethod.Get, "/sync/v1/notices", credential: DeviceCredential.Format(victim.DeviceId, attacker.Secret));

        Assert.Equal(HttpStatusCode.Unauthorized, spliced.StatusCode);
    }

    [PostgresFact]
    public async Task CredentialRenamedInTheDatabase_IsRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var (id, credential) = await CredentialFlows.CreatedAsync(browser);
        Assert.Equal(CredentialAuthOutcome.Accepted, await CredentialFlows.AuthenticateAsync(host, credential));
        await using (var context = host.Contexts.For(userId))
        {
            await context.ApiCredentials.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Name, "Trusted bank"));
        }

        Assert.Equal(CredentialAuthOutcome.Refused, await CredentialFlows.AuthenticateAsync(host, credential));
    }

    [PostgresFact]
    public async Task AccountsWithoutManifests_StillMeanTheMissingAnchorFileWasLost()
    {
        await using var host = IdentityHost.Start();
        await IdentityFlows.SeedAccountAsync(host.Contexts);
        var check = new AnchorFileCheck(
            host.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            host.Factory.Services.GetRequiredService<ManifestAnchors>(),
            Options.Create(new InstanceKeyOptions { AnchorFile = host.AnchorFile }),
            host.Factory.Services.GetRequiredService<IHostApplicationLifetime>(),
            NullLogger<AnchorFileCheck>.Instance);

        Assert.True(await check.IsMissingAsync(CancellationToken.None));
        File.Delete(host.AnchorFile + ".lost");
    }
}
