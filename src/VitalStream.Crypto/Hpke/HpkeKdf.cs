// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace VitalStream.Crypto.Hpke;

/// <summary>RFC 9180 §4 <c>LabeledExtract</c> and <c>LabeledExpand</c> over HKDF-SHA256.</summary>
internal static class HpkeKdf
{
    public const int HashSize = 32;

    /// <summary>Gets <c>"KEM" || I2OSP(0x0020, 2)</c>: DHKEM(X25519, HKDF-SHA256).</summary>
    public static ReadOnlySpan<byte> KemSuiteId => [0x4B, 0x45, 0x4D, 0x00, 0x20];

    /// <summary>Gets <c>"HPKE" || kem 0x0020 || kdf 0x0001 (HKDF-SHA256) || aead 0x0003 (ChaCha20Poly1305)</c>.</summary>
    public static ReadOnlySpan<byte> HpkeSuiteId => [0x48, 0x50, 0x4B, 0x45, 0x00, 0x20, 0x00, 0x01, 0x00, 0x03];

    private static ReadOnlySpan<byte> Version => "HPKE-v1"u8;

    public static void LabeledExtract(
        ReadOnlySpan<byte> suiteId,
        ReadOnlySpan<byte> salt,
        ReadOnlySpan<byte> label,
        ReadOnlySpan<byte> ikm,
        Span<byte> prk)
    {
        var labeledIkm = new byte[Version.Length + suiteId.Length + label.Length + ikm.Length];
        try
        {
            var rest = Append(labeledIkm, Version);
            rest = Append(rest, suiteId);
            rest = Append(rest, label);
            Append(rest, ikm);
            HKDF.Extract(HashAlgorithmName.SHA256, labeledIkm, salt, prk);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(labeledIkm);
        }
    }

    public static void LabeledExpand(
        ReadOnlySpan<byte> suiteId,
        ReadOnlySpan<byte> prk,
        ReadOnlySpan<byte> label,
        ReadOnlySpan<byte> info,
        Span<byte> output)
    {
        var labeledInfo = new byte[sizeof(ushort) + Version.Length + suiteId.Length + label.Length + info.Length];
        BinaryPrimitives.WriteUInt16BigEndian(labeledInfo, checked((ushort)output.Length));
        var rest = Append(labeledInfo.AsSpan(sizeof(ushort)), Version);
        rest = Append(rest, suiteId);
        rest = Append(rest, label);
        Append(rest, info);
        HKDF.Expand(HashAlgorithmName.SHA256, prk, output, labeledInfo);
    }

    private static Span<byte> Append(Span<byte> destination, ReadOnlySpan<byte> value)
    {
        value.CopyTo(destination);
        return destination[value.Length..];
    }
}
