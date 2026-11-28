// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Devices;

/// <summary>The device a credential belongs to, when it was accepted.</summary>
public sealed record DeviceAuthResult(DeviceAuthOutcome Outcome, Guid DeviceId = default, Guid UserId = default, bool NeedsReconfirm = false)
{
    public static DeviceAuthResult Refused(Guid deviceId) => new(DeviceAuthOutcome.Refused, deviceId);

    public static DeviceAuthResult Conflict(Guid deviceId) => new(DeviceAuthOutcome.Conflict, deviceId);

    public static readonly DeviceAuthResult Unknown = new(DeviceAuthOutcome.Unknown);
}
