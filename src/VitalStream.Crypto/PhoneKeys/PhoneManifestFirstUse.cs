// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// What a client without a pin got from the phone's screen, its QR code or the recovery kit, never from the server.
/// The two minimums stop a server from starting the client on an older state.
/// </summary>
public sealed record PhoneManifestFirstUse(Guid UserId, byte[] IdentityFingerprint, long MinKeyEpoch, long MinCounter)
{
    public override string ToString() => nameof(PhoneManifestFirstUse);
}
