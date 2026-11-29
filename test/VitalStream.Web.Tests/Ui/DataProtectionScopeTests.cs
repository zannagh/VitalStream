// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace VitalStream.Web.Tests.Ui;

/// <summary>
/// Pins that data protection is in memory for the whole host, so that changing it is a decision: whatever needs
/// protected data to outlive a restart must not use this provider.
/// </summary>
public sealed class DataProtectionScopeTests
{
    [Fact]
    public async Task DataProtection_IsInMemoryForTheWholeHost()
    {
        await using var factory = TestHost.Create();

        Assert.IsType<EphemeralDataProtectionProvider>(factory.Services.GetRequiredService<IDataProtectionProvider>());
    }
}
