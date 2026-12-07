// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

public enum RecoveryDeviceOutcome
{
    Added,
    BadRequest,

    /// <summary>The account's keys are not a phone's: there is nothing to recover.</summary>
    NotPhoneAccount,

    /// <summary>A recovery device is in use already.</summary>
    AlreadyOne,
}
