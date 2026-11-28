// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Devices;

/// <summary>Checks a phone's X25519 public key before it is stored, with the same rules as group keys.</summary>
public static class DeviceKeys
{
    public const int PublicKeySize = 32;

    /// <summary>False for a wrong size, a non-canonical encoding or a point of small order.</summary>
    public static bool IsAcceptable(ReadOnlySpan<byte> publicKey) => PublicKeyRules.IsAcceptableX25519(publicKey);
}
