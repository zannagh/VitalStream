// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.Devices;

/// <summary>What a payload sealed to a device key is bound to: opening it for another user, device or item fails.</summary>
/// <param name="UserId">Owner of the device.</param>
/// <param name="DeviceId">The device whose X25519 key the payload is sealed to.</param>
/// <param name="ItemId">The item carrying the payload, such as a write-queue id.</param>
public sealed record DeviceSealContext(Guid UserId, Guid DeviceId, Guid ItemId)
{
    public override string ToString() => nameof(DeviceSealContext);

    /// <summary>Encodes the HPKE <c>info</c>: <c>canon("VS1", "device", user_id, device_id, item_id)</c>.</summary>
    internal byte[] ToHpkeInfo() => new CanonicalWriter()
        .Add(Vs1Suite.Name)
        .Add(Vs1Suite.DeviceLabel)
        .Add(UserId)
        .Add(DeviceId)
        .Add(ItemId)
        .ToArray();
}
