// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

public sealed record RecoveryDeviceResult(RecoveryDeviceOutcome Outcome, Guid DeviceId = default, DateTimeOffset ExpiresAt = default)
{
    public override string ToString() => nameof(RecoveryDeviceResult);
}
