// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>A server-held manifest is published again only over the stored one the anchor vouches for.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedManifestPublishTests
{
    [PostgresFact]
    public async Task ATamperedStoredManifest_StopsTheNextRotation()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        async Task<byte[]> StoredAsync()
        {
            await using var read = host.Contexts.For(userId);
            return (await read.Users.AsNoTracking().SingleAsync()).Manifest!;
        }

        async Task PlantAsync(byte[] manifest)
        {
            await using var writer = host.Contexts.For(userId);
            await writer.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, manifest));
        }

        var older = await StoredAsync();
        Assert.True(await AccountSetupFlows.RotateGroupAsync(host, userId, browser, TypeGroup.Sleep));
        var current = await StoredAsync();
        var forged = current.ToArray();
        forged[^1] ^= 1;

        // An older genuine manifest, then one with a broken signature.
        foreach (var planted in new[] { older, forged })
        {
            await PlantAsync(planted);

            Assert.False(await AccountSetupFlows.RotateGroupAsync(host, userId, browser, TypeGroup.Vitals));
            Assert.Equal(planted, await StoredAsync());
        }

        await PlantAsync(current);
        Assert.True(await AccountSetupFlows.RotateGroupAsync(host, userId, browser, TypeGroup.Vitals));
    }
}
