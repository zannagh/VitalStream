// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Devices;

namespace VitalStream.Web.Sync;

/// <summary>The device a sync request authenticated as; set once by <see cref="DeviceAuthMiddleware"/>.</summary>
public sealed class DeviceCaller
{
    public Guid DeviceId { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>Gets a value indicating whether the device must be confirmed on the phone after a reset before it may upload.</summary>
    public bool NeedsReconfirm { get; private set; }

    public void Set(DeviceAuthResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (UserId != Guid.Empty)
        {
            throw new InvalidOperationException("The request already has a device.");
        }

        (DeviceId, UserId, NeedsReconfirm) = (result.DeviceId, result.UserId, result.NeedsReconfirm);
    }
}
