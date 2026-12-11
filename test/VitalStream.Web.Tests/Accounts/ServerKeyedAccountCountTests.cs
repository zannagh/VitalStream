// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Logging;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>The startup count covers accounts keyed by the server that still hold keys, and logs only the number.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedAccountCountTests
{
    [PostgresFact]
    public async Task Count_IsOnlyServerKeyedAccountsThatStillHoldWrappedKeys()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, _) = await PhoneSetupFlows.OwnerAsync(host);
        var counter = host.Factory.Services.GetServices<IHostedService>().OfType<ServerKeyedAccountCount>().Single();
        byte[] wrapped = [1, 2, 3];

        await SetAsync(host, userId, KeyAuthority.Phone, null);
        Assert.Equal(0, await counter.CountAsync(CancellationToken.None));
        await SetAsync(host, userId, KeyAuthority.Phone, wrapped);
        Assert.Equal(0, await counter.CountAsync(CancellationToken.None));
        await SetAsync(host, userId, KeyAuthority.Server, null);
        Assert.Equal(0, await counter.CountAsync(CancellationToken.None));
        await SetAsync(host, userId, KeyAuthority.Server, wrapped);
        Assert.Equal(1, await counter.CountAsync(CancellationToken.None));
    }

    [PostgresFact]
    public async Task Startup_LogsTheCountOnce_AndNothingPerAccount()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, _) = await PhoneSetupFlows.OwnerAsync(host);

        var text = host.Logs.Text;
        Assert.Equal(1, text.Split("Accounts whose keys the server holds").Length - 1);
        Assert.DoesNotContain(userId.ToString(), text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(3, true)]
    [InlineData(-1, false)]
    [InlineData("3", false)]
    public void Count_IsAllowedAsANonNegativeNumberOnly(object value, bool allowed)
    {
        Assert.Equal(allowed, AllowedLogFields.IsAllowed(ServerKeyedAccountCount.Category, "Count", value));
    }

    private static async Task SetAsync(IdentityHost host, Guid userId, KeyAuthority authority, byte[]? wrapped)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u
            .SetProperty(x => x.KeyAuthority, authority)
            .SetProperty(x => x.WrappedIdentityKey, wrapped));
    }
}
