// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

public enum RecoveryOutcome
{
    Waiting,
    BadRequest,
    NotPhoneAccount,
    Unavailable,

    /// <summary>Refused with <see cref="RecoveryResult.Reason"/>; nothing was stored.</summary>
    Refused,
}
