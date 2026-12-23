// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Devices;

/// <summary>The device a credential belongs to, when it was accepted.</summary>
/// <param name="Outcome">Whether the credential was accepted.</param>
/// <param name="DeviceId">The device it names.</param>
/// <param name="UserId">The device's account.</param>
/// <param name="NeedsReconfirm">The device must be confirmed by its owner after a reset before it uploads again.</param>
/// <param name="CancelOnly">The phone's unpairing is held back for a pending reset or deletion: it may only cancel that.</param>
/// <param name="Recovery">A recovery device: it may only read the manifest chain, the recovery seal and notices.</param>
/// <param name="SetupPhone">
/// The phone that enrolled with a setup code, or any device of an account that is not ready: it may only use setup, the
/// phone manifest and notices.
/// </param>
public sealed record DeviceAuthResult(
    DeviceAuthOutcome Outcome,
    Guid DeviceId = default,
    Guid UserId = default,
    bool NeedsReconfirm = false,
    bool CancelOnly = false,
    bool Recovery = false,
    bool SetupPhone = false)
{
    public static DeviceAuthResult Refused(Guid deviceId) => new(DeviceAuthOutcome.Refused, deviceId);

    public static DeviceAuthResult Conflict(Guid deviceId) => new(DeviceAuthOutcome.Conflict, deviceId);

    public static DeviceAuthResult Unavailable(Guid deviceId) => new(DeviceAuthOutcome.Unavailable, deviceId);

    public static readonly DeviceAuthResult Unknown = new(DeviceAuthOutcome.Unknown);
}
