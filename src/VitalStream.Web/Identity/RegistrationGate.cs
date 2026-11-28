// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Authentication.Passkeys;
using VitalStream.Core.Entities;
using VitalStream.Web.Configuration;

namespace VitalStream.Web.Identity;

/// <summary>Which ways of creating an account are open when a registration ceremony finishes.</summary>
public static class RegistrationGate
{
    /// <summary>
    /// The setup token and invites, which are redeemed when the account is saved, and uninvited sign-up only while the
    /// public sign-up flag is on. Further grants (other login providers) are added here with a start endpoint of their own.
    /// </summary>
    public static bool Allows(HttpContext http, RegistrationCeremony ceremony)
    {
        return ceremony.Grant switch
        {
            TokenPurpose.Setup or TokenPurpose.Invite => ceremony.GrantHash is not null,
            null => http.RequestServices.GetRequiredService<IOptions<SignUpOptions>>().Value.PublicEnabled,
            _ => false,
        };
    }

    /// <summary>
    /// Charges an uninvited sign-up to the instance-wide cap, once its passkey is verified, so that abandoned or failed
    /// ceremonies do not use it up. Other grants are not charged.
    /// </summary>
    public static bool Admits(HttpContext http, RegistrationCeremony ceremony)
    {
        if (ceremony.Grant is not null)
        {
            return true;
        }

        using var lease = http.RequestServices.GetRequiredService<OpenSignUpLimiter>().Limiter.AttemptAcquire();
        return lease.IsAcquired;
    }
}
