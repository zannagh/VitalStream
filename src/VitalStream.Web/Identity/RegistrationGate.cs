// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Passkeys;
using VitalStream.Core.Entities;

namespace VitalStream.Web.Identity;

/// <summary>Which ways of creating an account are open when a registration ceremony finishes.</summary>
public static class RegistrationGate
{
    /// <summary>
    /// Only the setup token for now. Further grants (invites, open sign-up, other login providers) are added here and get
    /// a start endpoint of their own.
    /// </summary>
    public static bool Allows(HttpContext http, RegistrationCeremony ceremony)
    {
        _ = http;
        return ceremony.Grant == TokenPurpose.Setup && ceremony.GrantHash is not null;
    }
}
