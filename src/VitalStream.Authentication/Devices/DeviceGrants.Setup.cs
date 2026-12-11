// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;

namespace VitalStream.Authentication.Devices;

/// <summary>The phone that enrols with a setup code (docs/phone-keys.md, setup): recorded, asked about and promoted.</summary>
public sealed partial class DeviceGrants
{
    /// <summary>Records the phone enrolling with a setup code. Call before its row commits; a failure stops the commit.</summary>
    public void GrantSetupPhone(Guid deviceId, Guid userId, ReadOnlySpan<byte> publicKey)
    {
        var grant = new DeviceGrant { UserId = userId, KeyHash = SHA256.HashData(publicKey), GrantedAt = time.GetUtcNow(), SetupPhone = true };
        lock (gate)
        {
            Store(new Dictionary<Guid, DeviceGrant>(Load()) { [deviceId] = grant });
        }
    }

    /// <summary>
    /// Makes the setup phone an ordinary phone, only if <paramref name="publicKey"/> is the key it enrolled with. Call
    /// inside the transaction that stores its first manifest and sets the account ready, before the commit: until that
    /// commits, the account is not ready and its devices still get only the setup surface. True when it is (now) one.
    /// </summary>
    public bool PromoteSetupPhone(Guid deviceId, Guid userId, ReadOnlySpan<byte> publicKey)
    {
        lock (gate)
        {
            if (!Load().TryGetValue(deviceId, out var grant) || grant.UserId != userId || !Matches(grant, publicKey))
            {
                return false;
            }

            if (grant.SetupPhone)
            {
                var promoted = Copy(grant, grant.Suspended);
                promoted.SetupPhone = false;
                Store(new Dictionary<Guid, DeviceGrant>(Load()) { [deviceId] = promoted });
            }

            return true;
        }
    }

    /// <summary>Whether the device is recorded for this account as the phone that enrolled with a setup code.</summary>
    public bool IsSetupPhone(Guid deviceId, Guid userId)
    {
        lock (gate)
        {
            return Load().TryGetValue(deviceId, out var grant) && grant.UserId == userId && grant.SetupPhone;
        }
    }
}
