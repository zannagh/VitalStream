// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Devices;

public enum DeviceAuthOutcome
{
    Accepted,

    /// <summary>Malformed, unknown, expired, unpaired, or a replaced secret (which also unpairs the device).</summary>
    Refused,

    /// <summary>The phone proposed a next secret while another proposed one is still unused.</summary>
    Conflict,
}
