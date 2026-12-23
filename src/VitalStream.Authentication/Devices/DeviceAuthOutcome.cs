// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Devices;

public enum DeviceAuthOutcome
{
    Accepted,

    /// <summary>
    /// A credential for an existing device that is wrong, expired, unpaired, or a replaced secret (which also unpairs the
    /// device). Limited per client address and device.
    /// </summary>
    Refused,

    /// <summary>Malformed, or naming no device. Limited per client address only.</summary>
    Unknown,

    /// <summary>The phone proposed a next secret while another proposed one is still unused.</summary>
    Conflict,

    /// <summary>
    /// Whether another phone took over cannot be told now, as the database holds nothing the anchor vouches for: no answer
    /// about the credential, so that the phone neither gets anything nor takes itself for unpaired.
    /// </summary>
    Unavailable,
}
