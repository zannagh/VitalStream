// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Whether a device may upload: not revoked, and not waiting for its owner's confirmation after a reset. The upload
/// endpoint (pairing and sync) refuses every other device; the confirmation flow on the device comes with it.
/// </summary>
public static class DeviceUploads
{
    public static bool MayUpload(Device device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return device.RevokedAt is null && !device.NeedsReconfirm;
    }
}
