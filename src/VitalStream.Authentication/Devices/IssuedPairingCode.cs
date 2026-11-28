// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Devices;

/// <summary>A new pairing code, shown once, with the identity key the phone is to pin.</summary>
public sealed record IssuedPairingCode(string Code, DateTimeOffset ExpiresAt, byte[] IdentityPublicKey)
{
    public override string ToString() => nameof(IssuedPairingCode);
}
