// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// Which phones may get something sealed to them (queued writes) or be woken for it: paired, not expired, not waiting
/// for their owner's confirmation after a reset (the database's view, <see cref="Active"/>), and recorded with exactly
/// their stored key in <see cref="DeviceGrants"/> (outside the database). Every path that seals to a phone, hands it
/// writes or wakes it uses both.
/// </summary>
public static class SealableDevices
{
    public static IQueryable<Device> Active(this IQueryable<Device> devices, DateTimeOffset now) =>
        devices.Where(d => d.RevokedAt == null && d.ExpiresAt > now && !d.NeedsReconfirm);

    public static bool Allows(this DeviceGrants grants, Device device)
    {
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(device);
        return grants.Allows(device.Id, device.UserId, device.PublicKey);
    }
}
