// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;
using Microsoft.AspNetCore.DataProtection;
using VitalStream.Authentication.Passkeys;

namespace VitalStream.Web.Tests.Identity;

public sealed class CeremonySealerTests
{
    private readonly TestClock clock = new();

    private readonly CeremonySealer sealer;

    public CeremonySealerTests()
    {
        var protector = new EphemeralDataProtectionProvider().CreateProtector(CeremonySealer.Purpose);
        sealer = new CeremonySealer(protector, new SpentCeremonies(clock), clock);
    }

    [Fact]
    public void Ceremony_OpensOnce_WithItsBinding()
    {
        var started = sealer.SealLogin(Login());

        Assert.NotNull(sealer.OpenLogin(started.Handle, started.Binding));
        Assert.Null(sealer.OpenLogin(started.Handle, started.Binding));
    }

    [Fact]
    public void Ceremony_WithoutItsBinding_DoesNotOpen_AndIsNotUsedUp()
    {
        var started = sealer.SealLogin(Login());
        var other = sealer.SealLogin(Login());

        Assert.Null(sealer.OpenLogin(started.Handle, binding: null));
        Assert.Null(sealer.OpenLogin(started.Handle, other.Binding));
        Assert.NotNull(sealer.OpenLogin(started.Handle, started.Binding));
    }

    [Fact]
    public void Ceremony_ExpiresAfterItsLifetime()
    {
        var started = sealer.SealLogin(Login());

        clock.Advance(CeremonySealer.Lifetime);

        Assert.Null(sealer.OpenLogin(started.Handle, started.Binding));
    }

    [Fact]
    public void LoginCeremony_DoesNotOpenAsARegistration()
    {
        var started = sealer.SealLogin(Login());

        Assert.Null(sealer.OpenRegistration(started.Handle, started.Binding));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-sealed")]
    [InlineData("CfDJ8AAAAAAAAAAAAAAAAAAAAAA")]
    public void ForgedHandle_DoesNotOpen(string handle)
    {
        Assert.Null(sealer.OpenLogin(handle, "binding"));
    }

    [Fact]
    public void TamperedHandle_DoesNotOpen()
    {
        var started = sealer.SealLogin(Login());
        var flipped = started.Handle[..^2] + (started.Handle[^2] == 'A' ? 'B' : 'A') + started.Handle[^1];

        Assert.Null(sealer.OpenLogin(flipped, started.Binding));
    }

    [Fact]
    public void FullSpentList_FailsClosed_UntilIdsExpire()
    {
        var spent = new SpentCeremonies(clock);
        var until = clock.Now + CeremonySealer.Lifetime;
        for (var i = 0; i < SpentCeremonies.Capacity; i++)
        {
            Assert.True(spent.TrySpend(Guid.NewGuid(), until));
        }

        Assert.False(spent.TrySpend(Guid.NewGuid(), until));
        clock.Advance(CeremonySealer.Lifetime);
        Assert.True(spent.TrySpend(Guid.NewGuid(), until + CeremonySealer.Lifetime));
    }

    private static LoginCeremony Login() => new(new AssertionOptions { Challenge = [1, 2, 3] });
}
