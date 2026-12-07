// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>What the app sends to become a recovery device: its X25519 key, the SHA-256 of its secret, and what it is.</summary>
public sealed record RecoveryDeviceRequest(byte[]? PublicKey, byte[]? SecretHash, string? Model, string? OsVersion)
{
    public override string ToString() => nameof(RecoveryDeviceRequest);
}
