// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Apple;
using VitalStream.Authentication.Passkeys;

namespace VitalStream.Web.Tests.Apple;

/// <summary>Apple's spent list, as the host registers it. No database.</summary>
public sealed class AppleSpentListTests
{
    [Fact]
    public void FillingTheAppleList_LeavesPasskeyCeremoniesWorking()
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<SpentCeremonies>();
        services.AddVitalStreamApple();
        using var provider = services.BuildServiceProvider();
        var nonces = provider.GetRequiredService<AppleAppNonces>();

        for (var i = 0; i < AppleSetup.SpentCapacity; i++)
        {
            Assert.True(nonces.TrySpend(Issued(nonces)));
        }

        Assert.False(nonces.TrySpend(Issued(nonces)));
        Assert.True(provider.GetRequiredService<SpentCeremonies>().TrySpend(Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(5)));
    }

    private static AppleAppNonce Issued(AppleAppNonces nonces) => Assert.IsType<AppleAppNonce>(nonces.Open(nonces.Issue().Handle));
}
