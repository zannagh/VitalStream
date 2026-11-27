// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Passkeys;
using VitalStream.Core.Entities;
using VitalStream.Web.Configuration;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Tests.Identity;

/// <summary>The check when a registration finishes, so that turning public sign-up off also stops ceremonies in flight.</summary>
public sealed class RegistrationGateTests
{
    [Theory]
    [InlineData(TokenPurpose.Setup, true, false, true)]
    [InlineData(TokenPurpose.Invite, true, false, true)]
    [InlineData(TokenPurpose.Setup, false, true, false)]
    [InlineData(TokenPurpose.Invite, false, true, false)]
    [InlineData(TokenPurpose.Pairing, true, true, false)]
    [InlineData(null, false, false, false)]
    [InlineData(null, false, true, true)]
    public void Gate_OpensOnlyForRedeemableGrants_OrUninvitedWhileTheFlagIsOn(
        TokenPurpose? grant,
        bool hasHash,
        bool publicEnabled,
        bool expected)
    {
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton(Options.Create(new SignUpOptions { PublicEnabled = publicEnabled }))
                .BuildServiceProvider(),
        };
        var ceremony = new RegistrationCeremony(null!, Guid.NewGuid(), "Synthetic", grant, hasHash ? new byte[32] : null);

        Assert.Equal(expected, RegistrationGate.Allows(http, ceremony));
    }
}
