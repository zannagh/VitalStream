// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Hpke;

namespace VitalStream.Crypto.Devices;

/// <summary>
/// Seals a payload, such as a write-queue item, to a device's X25519 key with the VS1 HPKE suite, base mode, empty
/// AAD. Only that device can open it; the server keeps the public half only.
/// </summary>
public static class DeviceSeal
{
    public static HpkeSealed Seal(PublicKey deviceKey, DeviceSealContext context, ReadOnlySpan<byte> payload)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Vs1Hpke.Seal(deviceKey, context.ToHpkeInfo(), [], payload);
    }

    /// <summary>Seals to a device's stored public key (32 raw bytes, checked with <see cref="DeviceKeys.IsAcceptable"/>).</summary>
    /// <exception cref="CryptographicException">The stored key is malformed or of small order.</exception>
    public static HpkeSealed Seal(ReadOnlySpan<byte> devicePublicKey, DeviceSealContext context, ReadOnlySpan<byte> payload)
    {
        if (!DeviceKeys.IsAcceptable(devicePublicKey)
            || !PublicKey.TryImport(KeyAgreementAlgorithm.X25519, devicePublicKey, KeyBlobFormat.RawPublicKey, out var key))
        {
            throw new CryptographicException("The device key is not acceptable.");
        }

        return Seal(key!, context, payload);
    }

    /// <summary>Opens a payload with the device's private key.</summary>
    /// <exception cref="CryptographicException">The payload was sealed to another key or context, or was changed.</exception>
    public static byte[] Open(Key deviceKey, DeviceSealContext context, HpkeSealed sealedPayload)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(sealedPayload);
        ArgumentNullException.ThrowIfNull(sealedPayload.Ciphertext);
        if (sealedPayload.Ciphertext.Length < Vs1Hpke.TagSize)
        {
            throw new CryptographicException("HPKE decryption failed.");
        }

        var payload = new byte[sealedPayload.Ciphertext.Length - Vs1Hpke.TagSize];
        Vs1Hpke.Open(deviceKey, sealedPayload.EncapsulatedKey, context.ToHpkeInfo(), [], sealedPayload.Ciphertext, payload);
        return payload;
    }

    /// <summary>Seals with a caller-chosen ephemeral key. Only test vectors use this.</summary>
    internal static HpkeSealed Seal(PublicKey deviceKey, DeviceSealContext context, ReadOnlySpan<byte> payload, Key ephemeral) =>
        Vs1Hpke.Seal(deviceKey, context.ToHpkeInfo(), [], payload, ephemeral);
}
