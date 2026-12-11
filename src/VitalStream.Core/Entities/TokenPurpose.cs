// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>What a single-use token may be redeemed for.</summary>
public enum TokenPurpose
{
    Setup,
    Invite,
    Pairing,

    /// <summary>The code of a setup QR: enrols the first phone of an account that waits for one.</summary>
    PhoneSetup,

    /// <summary>The code of a recovery QR: enrols a new iPhone as the recovery device of an account whose phone holds its keys.</summary>
    RecoveryDevice,
}
