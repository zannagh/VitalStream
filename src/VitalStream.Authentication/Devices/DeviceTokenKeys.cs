// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Crypto;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// The stored form of a device secret's hash: the phone presents (or proposes) <c>SHA-256(secret)</c>, and the server
/// stores and compares <c>HMAC(pepper-derived row key, canon("VS1", "device-token", device_id, user_id, hash))</c>.
/// Someone who can write the database but not read the key file cannot give a device row a secret they know, and the
/// stored value of one device's secret (their own phone's, say) is worthless on any other device's row or on the same
/// row moved to another account, so they cannot act as a phone.
/// Replacing the pepper signs every phone out (pair them again).
/// </summary>
public sealed class DeviceTokenKeys(InstanceKeys instance)
{
    public byte[] Stored(Guid deviceId, Guid userId, byte[] secretHash) =>
        CredentialRowMac.Compute(
            instance.Pepper,
            new CanonicalWriter().Add(Vs1Suite.Name).Add("device-token").Add(deviceId).Add(userId).Add(secretHash).ToArray());

    public override string ToString() => nameof(DeviceTokenKeys);
}
