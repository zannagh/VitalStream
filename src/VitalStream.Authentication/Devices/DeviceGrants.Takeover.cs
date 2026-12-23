// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Devices;

/// <summary>The recovery device that became the account's phone (docs/phone-keys.md, recovery and a new phone).</summary>
public sealed partial class DeviceGrants
{
    /// <summary>The recorded recovery devices of every account. Changes nothing.</summary>
    public IReadOnlyList<(Guid DeviceId, Guid UserId)> RecoveryDevices()
    {
        lock (gate)
        {
            return [.. Load().Where(e => e.Value.Recovery).Select(e => (e.Key, e.Value.UserId))];
        }
    }

    /// <summary>
    /// Makes the account's recovery device an ordinary phone, with the key it enrolled with, and removes every other phone
    /// of the account, in one write: the file never names both, or neither. Call only once the vouched pin names the device.
    /// True when it is (now) an ordinary phone; false, changing nothing, for a device the file does not record.
    /// </summary>
    public bool MakeOnlyPhone(Guid deviceId, Guid userId)
    {
        lock (gate)
        {
            if (!Load().TryGetValue(deviceId, out var grant) || grant.UserId != userId || grant.SetupPhone)
            {
                return false;
            }

            if (grant.Recovery)
            {
                var next = Load().Where(e => e.Value.UserId != userId).ToDictionary();
                next[deviceId] = new DeviceGrant { UserId = userId, KeyHash = grant.KeyHash, GrantedAt = time.GetUtcNow() };
                Store(next);
            }

            return true;
        }
    }
}
