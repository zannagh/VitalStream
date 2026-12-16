// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>The test batch never seals to a key the account's phone did not list.</summary>
[Trait("Db", "Postgres")]
public sealed class SyntheticBatchTests
{
    [PostgresFact]
    public async Task AnAccountSetToPhoneKeys_WithoutAPhoneManifest_IsRefused_ThoughServerGroupKeysAreStillStored()
    {
        await using var host = IdentityHost.Start();
        var (userId, phone) = await PhoneAccounts.WithoutManifestAsync(host);
        using var owned = phone;
        await using (var context = host.Contexts.For(userId))
        {
            Assert.True(await context.GroupKeys.AnyAsync());
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()]));
    }
}
