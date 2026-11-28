// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// The native calls resolve on this platform. Whether locking succeeds depends on the machine's memlock limit; the
/// container smoke test checks both outcomes.
/// </summary>
public sealed class MemoryGuardTests
{
    [Fact]
    public void Probe_AndCoreLimit_RunWithoutNativeErrors()
    {
        var exception = Record.Exception(() =>
        {
            _ = MemoryGuard.CanLockMemory();
            MemoryGuard.Apply(allowUnlockedMemory: true);
        });

        Assert.Null(exception);
    }
}
