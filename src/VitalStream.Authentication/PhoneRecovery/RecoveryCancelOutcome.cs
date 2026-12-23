// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

public enum RecoveryCancelOutcome
{
    Cancelled,

    /// <summary>
    /// Cancelled, but a takeover is still proposed and the database holds no head the anchor vouches for, so it could not be
    /// ended: only removing the recovery device makes sure of it.
    /// </summary>
    CancelledTakeoverOpen,

    /// <summary>No recovery waits.</summary>
    NotFound,

    /// <summary>The device may not cancel it: neither the pinned phone nor the recovery device that asked.</summary>
    Forbidden,
}
