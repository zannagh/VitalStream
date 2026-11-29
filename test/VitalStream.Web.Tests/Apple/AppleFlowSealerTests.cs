// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using VitalStream.Authentication.Apple;
using VitalStream.Authentication.Passkeys;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Apple;

/// <summary>The sealed state in the correlation cookie: bound to its state, its provider and its lifetime, and single use.</summary>
public sealed class AppleFlowSealerTests
{
    private readonly TestClock clock = new();

    private readonly AppleFlowSealer sealer;

    public AppleFlowSealerTests()
    {
        sealer = new AppleFlowSealer(new EphemeralDataProtectionProvider().CreateProtector(AppleFlowSealer.Purpose), new SpentCeremonies(clock), clock);
    }

    [Fact]
    public void Flow_OpensOnceWithItsOwnState()
    {
        var (flow, sealedFlow) = sealer.Start(AppleIntent.SignIn, null, null, null);

        Assert.Equal(flow, sealer.Open(sealedFlow, flow.State));
        Assert.Null(sealer.Open(sealedFlow, flow.State));
    }

    [Fact]
    public void ForgedCookieOrState_IsRefused()
    {
        var (flow, sealedFlow) = sealer.Start(AppleIntent.SignIn, null, null, null);

        Assert.Null(sealer.Open("forged-" + sealedFlow[7..], flow.State));
        Assert.Null(sealer.Open(sealedFlow, "forged-state"));
        Assert.Null(sealer.Open(null, flow.State));
        Assert.Null(sealer.Open(sealedFlow, null));
    }

    [Fact]
    public void StateOfAnotherBrowsersFlow_IsRefused()
    {
        var (mine, mineSealed) = sealer.Start(AppleIntent.SignIn, null, null, null);
        var (theirs, _) = sealer.Start(AppleIntent.SignIn, null, null, null);

        Assert.Null(sealer.Open(mineSealed, theirs.State));
        Assert.Equal(mine, sealer.Open(mineSealed, mine.State));
    }

    [Fact]
    public void ExpiredFlow_IsRefused()
    {
        var (flow, sealedFlow) = sealer.Start(AppleIntent.SignIn, null, null, null);
        clock.Advance(AppleFlowSealer.Lifetime);

        Assert.Null(sealer.Open(sealedFlow, flow.State));
    }

    [Fact]
    public void FlowSealedForAnotherPurpose_IsRefused()
    {
        var provider = new EphemeralDataProtectionProvider();
        var other = new AppleFlowSealer(provider.CreateProtector("VitalStream.Other.v1"), new SpentCeremonies(clock), clock);
        var mine = new AppleFlowSealer(provider.CreateProtector(AppleFlowSealer.Purpose), new SpentCeremonies(clock), clock);
        var (flow, sealedFlow) = other.Start(AppleIntent.Link, Guid.NewGuid(), [1], null);

        Assert.Null(mine.Open(sealedFlow, flow.State));
    }

    [Fact]
    public void Nonce_SentToAppleIsTheHexSha256OfTheRawNonce()
    {
        var expected = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("raw")));

        Assert.Equal(expected, AppleFlowSealer.NonceFor("raw"));
        Assert.NotEqual("raw", AppleFlowSealer.NonceFor("raw"));
    }
}
